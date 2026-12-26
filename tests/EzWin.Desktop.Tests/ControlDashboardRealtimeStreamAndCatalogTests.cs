using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using Xunit;

namespace EzWin.Desktop.Tests;

public class ControlDashboardRealtimeStreamAndCatalogTests
{
    [Fact]
    public async Task IdleEventConnectionDoesNotPreventNavigation()
    {
        using var ui = new UiThread();
        using var host = new HostBoundary();
        host.Get("/api/v3/admin/plugins", """{"plugins":[{"id":"local.player","name":"Player"}]}""");
        using var window = new MainWindowViewModel(host.Client);

        // Do not await startup before obtaining the stream: a synchronous read would block startup itself.
        var opening = ui.InvokeAsync(window.InitializeAsync);
        using var stream = await host.ConnectionAsync();
        await stream.Reading;
        await opening;
        await ui.InvokeAsync(() => window.NavigateToAsync(DesktopNavigationPage.Plugins));

        Assert.Equal("Player", Assert.Single(window.Plugins.Plugins).Name);
        await ui.InvokeAsync(() => { window.Dispose(); return Task.CompletedTask; });
    }

    [Fact]
    public async Task LiveMediaProgressNeverRevertsToAnOlderRevision()
    {
        using var host = new HostBoundary();
        AddMediaCard(host);
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        var title = Assert.IsType<TextElementModel>(Assert.Single(window.Dashboard.Cards).UiModel);
        Assert.Equal("First track", title.ResolvedText);

        stream.WriteFrame("id: 11\nevent: state.changed\ndata: {\"revision\":11,\ndata: \"pluginId\":\"local.player\",\"state\":{\"title\":\"Second track\"}}\n\n");
        await stream.AfterFramesAsync();
        Assert.Equal("Second track", title.ResolvedText);

        stream.Send("state.changed", """{"revision":9,"pluginId":"local.player","state":{"title":"Old track"}}""");
        await stream.AfterFramesAsync();
        Assert.Equal("Second track", title.ResolvedText);
    }

    [Fact]
    public async Task MissedStateUpdatesRecoverTheLatestAuthoritativeSnapshot()
    {
        using var host = new HostBoundary();
        AddMediaCard(host);
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        var title = Assert.IsType<TextElementModel>(Assert.Single(window.Dashboard.Cards).UiModel);
        Assert.Equal("First track", title.ResolvedText);

        host.Get("/api/v3/state", """{"revision":13,"states":{"local.player":{"title":"Current track"}}}""");
        stream.Send("state.changed", """{"revision":12,"pluginId":"local.player","state":{"title":"Missed track"}}""");
        await stream.AfterFramesAsync();

        Assert.Equal("Current track", title.ResolvedText);
    }

    [Fact]
    public async Task CatalogChangeDropsDisabledPluginAndOffersTheNewlyAvailableAction()
    {
        using var host = new HostBoundary();
        AddMediaCard(host);
        host.Reply(HttpMethod.Post, "/api/v3/commands/local.launcher/launch", """{"success":true}""");
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        Assert.Equal("Player", Assert.Single(window.Dashboard.Cards).PluginName);

        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.launcher","name":"Launcher","ui":{"root":
              {"type":"Button","label":"Open editor","command":"launch","args":{"appId":"editor"}}
            }}]}
            """);
        stream.Send("catalog.changed", "{}");
        await stream.AfterFramesAsync();

        var button = Assert.IsType<ButtonElementModel>(Assert.Single(window.Dashboard.Cards).UiModel);
        Assert.True((await button.ConfirmAndExecuteAsync())?.Success);
        Assert.Single(host.Requests(HttpMethod.Post, "/api/v3/commands/local.launcher/launch")).AssertJson("""{"appId":"editor"}""");
    }

    private static void AddMediaCard(HostBoundary host)
    {
        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.player","name":"Player","ui":{"root":{"type":"Text","value":"$state.title"}}}]}
            """);
        host.Get("/api/v3/state", """{"revision":10,"states":{"local.player":{"title":"First track"}}}""");
    }
}
