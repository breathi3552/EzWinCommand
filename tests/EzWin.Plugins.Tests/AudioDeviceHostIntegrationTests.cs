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

public class AudioDeviceHostIntegrationFixture : WebApplicationFactory<Program>
{
    public string PluginsDirectory { get; }
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinAudioDeviceFixture_" + Guid.NewGuid().ToString("N"));

    public AudioDeviceHostIntegrationFixture()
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

public class AudioDeviceHostIntegrationTests : IClassFixture<AudioDeviceHostIntegrationFixture>
{
    private readonly HttpClient _client;

    public AudioDeviceHostIntegrationTests(AudioDeviceHostIntegrationFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task Host_DiscoversAndLoadsAudioDevicePlugin_CatalogAndStateMatch()
    {
        // 1. GET /api/v3/catalog
        var catRes = await _client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var catalog = await catRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);

        var audioPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.audio-device");
        Assert.Equal("音量与音频设备", audioPlugin.Name);
        Assert.Contains(audioPlugin.Commands, c => c.Id == "set_volume");
        Assert.Contains(audioPlugin.Commands, c => c.Id == "set_mute");
        Assert.Contains(audioPlugin.Commands, c => c.Id == "set_default_output");
        Assert.Contains(audioPlugin.Commands, c => c.Id == "set_default_input");

        Assert.NotNull(audioPlugin.Ui?.Root);
        var column = Assert.IsType<ColumnNode>(audioPlugin.Ui.Root);
        Assert.Equal(4, column.Children.Count);
        Assert.IsType<SliderNode>(column.Children[0]);
        Assert.IsType<SwitchNode>(column.Children[1]);
        Assert.IsType<SelectNode>(column.Children[2]);
        Assert.IsType<SelectNode>(column.Children[3]);

        // 2. GET /api/v3/state
        var stateRes = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.True(state.States.ContainsKey("ezwin.audio-device"));

        // 3. Post invalid command
        var invalidCmdRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.audio-device/set_volume",
            JsonContent.Create(new { volume = 150 }));
        Assert.Equal(HttpStatusCode.BadRequest, invalidCmdRes.StatusCode);
    }
}
