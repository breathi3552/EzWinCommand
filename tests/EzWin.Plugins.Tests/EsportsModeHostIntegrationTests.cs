using System.Net;
using System.Net.Http.Json;
using EzWin.Host;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Plugins.Tests;

public class EsportsModeHostIntegrationFixture : WebApplicationFactory<Program>
{
    public string PluginsDirectory { get; }
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinEsportsModeFixture_" + Guid.NewGuid().ToString("N"));

    public EsportsModeHostIntegrationFixture()
    {
        PluginsDirectory = FindArtifactsDirectory();
    }

    private static string FindArtifactsDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var target = Path.Combine(current.FullName, "artifacts", "dev-plugins");
            if (Directory.Exists(target))
            {
                return target;
            }
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("Could not find 'artifacts/dev-plugins' directory.");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_tempDataDir);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Plugins:Directory"] = PluginsDirectory,
                ["Plugins:DataDirectory"] = _tempDataDir,
                ["Mdns:Enabled"] = "false"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_tempDataDir))
        {
            try { Directory.Delete(_tempDataDir, true); } catch { }
        }
    }
}

public class EsportsModeHostIntegrationTests : IClassFixture<EsportsModeHostIntegrationFixture>
{
    private readonly HttpClient _client;

    public EsportsModeHostIntegrationTests(EsportsModeHostIntegrationFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task Host_DiscoversAndLoadsAllThreePlugins_CatalogAndStateMatch()
    {
        // 1. GET /api/v3/catalog
        var catRes = await _client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var catalog = await catRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);

        var launcherPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.application-launcher");
        Assert.Equal("应用启动与进程控制", launcherPlugin.Name);
        Assert.Contains(launcherPlugin.Commands, c => c.Id == "launch_app");
        Assert.Contains(launcherPlugin.Commands, c => c.Id == "open_uri");
        Assert.Contains(launcherPlugin.Commands, c => c.Id == "terminate_process");

        var esportsPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.esports-mode");
        Assert.Equal("电竞模式", esportsPlugin.Name);
        Assert.Contains(esportsPlugin.Commands, c => c.Id == "enter_esports");
        Assert.Contains(esportsPlugin.Commands, c => c.Id == "exit_esports");
        Assert.Contains(esportsPlugin.Commands, c => c.Id == "update_settings");

        var audioPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.audio-device");
        Assert.NotNull(audioPlugin);

        // Verify EsportsMode UI descriptor
        Assert.NotNull(esportsPlugin.Ui?.Root);
        var root = Assert.IsType<ColumnNode>(esportsPlugin.Ui.Root);
        var topRow = Assert.IsType<RowNode>(root.Children[0]);
        Assert.Equal(2, topRow.Children.Count);
        var textNode = Assert.IsType<TextNode>(root.Children[1]);
        Assert.Equal("$state.status", textNode.Value);
        var bottomSection = Assert.IsType<SectionNode>(root.Children[2]);
        Assert.True(bottomSection.Collapsible);
        Assert.True(bottomSection.Collapsed);

        // 2. GET /api/v3/state
        var stateRes = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.True(state.States.ContainsKey("ezwin.application-launcher"));
        Assert.True(state.States.ContainsKey("ezwin.esports-mode"));
        Assert.True(state.States.ContainsKey("ezwin.audio-device"));
    }

    [Fact]
    public async Task Host_EsportsMode_EnterWithoutConfig_FailsWithValidationStage()
    {
        var enterRes = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.esports-mode/enter_esports", new { });
        Assert.Equal(HttpStatusCode.OK, enterRes.StatusCode);

        var result = await enterRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("VALIDATION_ERROR", result.ErrorCode);
    }

    [Fact]
    public async Task Host_EsportsMode_UpdateSettingsAndExit_ExecutesSuccessfully()
    {
        // 0. Get current default audio device from state (to use a real device that exists on this machine)
        var stateRes = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);

        string? realAudioId = null;
        if (state.States.TryGetValue("ezwin.audio-device", out var audioStateObj))
        {
            var audioJson = System.Text.Json.JsonSerializer.Serialize(audioStateObj);
            using var audioDoc = System.Text.Json.JsonDocument.Parse(audioJson);
            if (audioDoc.RootElement.TryGetProperty("defaultOutputId", out var devProp))
            {
                realAudioId = devProp.GetString();
            }
        }

        // 1. Update settings
        var updatePayload = new Dictionary<string, object?>
        {
            ["yyRoomId"] = "12345678",
            ["steamPath"] = @"C:\Program Files (x86)\Steam\steam.exe"
        };
        if (!string.IsNullOrWhiteSpace(realAudioId))
        {
            updatePayload["enterAudioDevice"] = realAudioId;
            updatePayload["exitAudioDevice"] = realAudioId;
        }

        var updateRes = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.esports-mode/update_settings", updatePayload);
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);
        var updateResult = await updateRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(updateResult);
        Assert.True(updateResult.Success);

        // 2. Execute exit_esports (terminates cs2 and yy, restores audio)
        var exitRes = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.esports-mode/exit_esports", new { });
        Assert.Equal(HttpStatusCode.OK, exitRes.StatusCode);
        var exitResult = await exitRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(exitResult);
        Assert.True(exitResult.Success, $"exit_esports failed: {exitResult.ErrorCode}: {exitResult.Message}");
    }

    [Fact]
    public async Task Host_ApplicationLauncher_TerminateProcess_ExecutesSuccessfully()
    {
        var res = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.application-launcher/terminate_process", new
        {
            processName = "nonexistent_proc_name_123"
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var result = await res.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task Host_ApplicationLauncher_LaunchApp_WithBareExecutablePath_IsRejected_ReturnsInvalidArguments()
    {
        var res = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.application-launcher/launch_app", new
        {
            executablePath = "cmd.exe",
            arguments = "/c calc"
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var result = await res.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task Host_ApplicationLauncher_LaunchApp_WithNonWhitelistedEntryId_IsRejected_ReturnsEntryNotFound()
    {
        var res = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.application-launcher/launch_app", new
        {
            entryId = "malicious_unregistered_app"
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var result = await res.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("ENTRY_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task Host_EsportsMode_EnterWithNonexistentAudioDevice_StopsAtSwitchAudioStage()
    {
        // 1. Update settings with an invalid audio device
        var updateRes = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.esports-mode/update_settings", new
        {
            yyRoomId = "999999",
            steamPath = @"C:\Program Files (x86)\Steam\steam.exe",
            enterAudioDevice = "Definitely_NonExistent_Audio_Endpoint_Id_404"
        });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        // 2. Trigger enter_esports -> Should fail immediately at audio switch stage without starting subsequent steps
        var enterRes = await _client.PostAsJsonAsync("/api/v3/commands/ezwin.esports-mode/enter_esports", new { });
        Assert.Equal(HttpStatusCode.OK, enterRes.StatusCode);

        var enterResult = await enterRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(enterResult);
        Assert.False(enterResult.Success);
        Assert.Equal("AUDIO_SWITCH_FAILED", enterResult.ErrorCode);

        var json = System.Text.Json.JsonSerializer.Serialize(enterResult.Data);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("switch_audio", doc.RootElement.GetProperty("failedStage").GetString());
    }
}
