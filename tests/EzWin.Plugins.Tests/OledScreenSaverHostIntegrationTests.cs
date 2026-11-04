using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Host;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Plugins.Tests;

public class OledScreenSaverHostIntegrationFixture : WebApplicationFactory<Program>
{
    public string PluginsDirectory { get; }
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinOledFixture_" + Guid.NewGuid().ToString("N"));

    public OledScreenSaverHostIntegrationFixture()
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

public class OledScreenSaverHostIntegrationTests : IClassFixture<OledScreenSaverHostIntegrationFixture>
{
    private readonly HttpClient _client;

    public OledScreenSaverHostIntegrationTests(OledScreenSaverHostIntegrationFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task Host_DiscoversAndLoadsOledScreenSaverPlugin_CatalogStateAndCommandsWork()
    {
        // 1. GET /api/v3/catalog
        var catRes = await _client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var catalog = await catRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);

        var oledPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.oled-screen-saver");
        Assert.Equal("OLED 循环护屏", oledPlugin.Name);
        Assert.Contains(oledPlugin.Commands, c => c.Id == "start_protection");
        Assert.Contains(oledPlugin.Commands, c => c.Id == "cancel_protection");

        Assert.NotNull(oledPlugin.Ui?.Root);
        var rootColumn = Assert.IsType<ColumnNode>(oledPlugin.Ui.Root);
        Assert.True(rootColumn.Children.Count >= 3);

        var titleRow = Assert.IsType<RowNode>(rootColumn.Children[0]);
        var badgeText = Assert.Single(titleRow.Children, n => n is TextNode t && t.Variant == "badge");
        Assert.Equal("$state.statusText", ((TextNode)badgeText).Value);

        var progressNode = Assert.IsType<ProgressNode>(rootColumn.Children[1]);
        Assert.Equal("$state.remainingSeconds", progressNode.Value?.ToString());

        var btnRow = Assert.IsType<RowNode>(rootColumn.Children[2]);
        var startBtn = Assert.Single(btnRow.Children, n => n is ButtonNode b && b.Command == "start_protection");
        Assert.Equal("进入护屏", ((ButtonNode)startBtn).Label);

        // 2. GET /api/v3/state
        var stateRes = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.True(state.States.ContainsKey("ezwin.oled-screen-saver"));

        var oledStateElem = (JsonElement)state.States["ezwin.oled-screen-saver"];
        Assert.True(oledStateElem.TryGetProperty("phase", out var phaseProp));
        Assert.Equal("Idle", phaseProp.GetString());
        Assert.True(oledStateElem.TryGetProperty("isActive", out var isActiveProp));
        Assert.False(isActiveProp.GetBoolean());

        // 3. POST /api/v3/commands/ezwin.oled-screen-saver/start_protection
        var startRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.oled-screen-saver/start_protection",
            null);
        Assert.Equal(HttpStatusCode.OK, startRes.StatusCode);
        var startResult = await startRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(startResult);
        Assert.True(startResult.Success);

        // Verify state is now active / initial countdown
        var stateAfterStartRes = await _client.GetAsync("/api/v3/state");
        var stateAfterStart = await stateAfterStartRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(stateAfterStart);
        var activeStateElem = (JsonElement)stateAfterStart.States["ezwin.oled-screen-saver"];
        Assert.True(activeStateElem.GetProperty("isActive").GetBoolean());
        Assert.Equal("InitialCountdown", activeStateElem.GetProperty("phase").GetString());

        // 4. POST /api/v3/commands/ezwin.oled-screen-saver/cancel_protection
        var cancelRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.oled-screen-saver/cancel_protection",
            null);
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        var cancelResult = await cancelRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(cancelResult);
        Assert.True(cancelResult.Success);

        // Verify state is now idle
        var stateAfterCancelRes = await _client.GetAsync("/api/v3/state");
        var stateAfterCancel = await stateAfterCancelRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(stateAfterCancel);
        var idleStateElem = (JsonElement)stateAfterCancel.States["ezwin.oled-screen-saver"];
        Assert.False(idleStateElem.GetProperty("isActive").GetBoolean());
        Assert.Equal("Idle", idleStateElem.GetProperty("phase").GetString());

        // 5. POST invalid command
        var invalidCmdRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.oled-screen-saver/invalid_cmd",
            null);
        Assert.Equal(HttpStatusCode.NotFound, invalidCmdRes.StatusCode);
    }
}
