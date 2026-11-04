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

public class MediaPlaybackHostIntegrationFixture : WebApplicationFactory<Program>
{
    public string PluginsDirectory { get; }
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinMediaPlaybackFixture_" + Guid.NewGuid().ToString("N"));

    public MediaPlaybackHostIntegrationFixture()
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

public class MediaPlaybackHostIntegrationTests : IClassFixture<MediaPlaybackHostIntegrationFixture>
{
    private readonly HttpClient _client;

    public MediaPlaybackHostIntegrationTests(MediaPlaybackHostIntegrationFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task Host_DiscoversAndLoadsMediaPlaybackPlugin_CatalogAndStateMatch()
    {
        // 1. GET /api/v3/catalog
        var catRes = await _client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var catalog = await catRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);

        var mediaPlugin = Assert.Single(catalog.Plugins, p => p.Id == "ezwin.media-playback");
        Assert.Equal("媒体播放控制", mediaPlugin.Name);
        Assert.Contains(mediaPlugin.Commands, c => c.Id == "play_pause");
        Assert.Contains(mediaPlugin.Commands, c => c.Id == "previous");
        Assert.Contains(mediaPlugin.Commands, c => c.Id == "next");

        Assert.NotNull(mediaPlugin.Ui?.Root);
        var rootColumn = Assert.IsType<ColumnNode>(mediaPlugin.Ui.Root);
        Assert.Equal(2, rootColumn.Children.Count);

        var infoRow = Assert.IsType<RowNode>(rootColumn.Children[0]);
        Assert.Equal(2, infoRow.Children.Count);
        var img = Assert.IsType<ImageNode>(infoRow.Children[0]);
        Assert.Equal("$state.coverHash", img.Source);

        var buttonRow = Assert.IsType<RowNode>(rootColumn.Children[1]);
        Assert.Equal(3, buttonRow.Children.Count);
        Assert.IsType<ButtonNode>(buttonRow.Children[0]);
        Assert.IsType<ButtonNode>(buttonRow.Children[1]);
        Assert.IsType<ButtonNode>(buttonRow.Children[2]);

        // 2. GET /api/v3/state
        var stateRes = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.True(state.States.ContainsKey("ezwin.media-playback"));

        var mediaStateElem = (JsonElement)state.States["ezwin.media-playback"];
        Assert.True(mediaStateElem.TryGetProperty("hasActiveSession", out _));
        Assert.True(mediaStateElem.TryGetProperty("playbackStatus", out _));
        Assert.True(mediaStateElem.TryGetProperty("playPauseIcon", out _));

        // 3. Post command to media playback plugin
        var cmdRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.media-playback/play_pause",
            null);
        Assert.Equal(HttpStatusCode.OK, cmdRes.StatusCode);

        var cmdResult = await cmdRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(cmdResult);
        // On headless / no media session environment, it returns failure without throwing
        if (!cmdResult.Success)
        {
            Assert.Equal("NO_ACTIVE_SESSION", cmdResult.ErrorCode);
        }

        // 4. Post invalid command
        var invalidCmdRes = await _client.PostAsync(
            "/api/v3/commands/ezwin.media-playback/invalid_cmd",
            null);
        Assert.Equal(HttpStatusCode.NotFound, invalidCmdRes.StatusCode);
    }
}
