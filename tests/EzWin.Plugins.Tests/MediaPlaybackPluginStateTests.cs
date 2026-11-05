using EzWin.Plugin.MediaPlayback;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginStateTests
{
    [Fact]
    public void Describe_UiImageNode_HasMusicIcon()
    {
        var plugin = new MediaPlaybackPlugin(new FakeMediaSessionBackend());
        var descriptor = plugin.Describe();

        Assert.NotNull(descriptor.Ui);
        Assert.NotNull(descriptor.Ui.Root);

        var col = Assert.IsType<EzWin.PluginAbstractions.Ui.ColumnNode>(descriptor.Ui.Root);
        var row = Assert.IsType<EzWin.PluginAbstractions.Ui.RowNode>(col.Children[0]);
        var img = Assert.IsType<EzWin.PluginAbstractions.Ui.ImageNode>(row.Children[0]);

        Assert.Equal("music", img.Icon);
    }

    [Fact]
    public async Task Initialize_WithNoSessions_PublishesEmptyState()
    {
        var backend = new FakeMediaSessionBackend();
        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var published = Assert.Single(hostContext.PublishedStates);
        var state = Assert.IsType<MediaPlaybackPluginState>(published);

        Assert.False(state.HasActiveSession);
        Assert.Null(state.SourceAppId);
        Assert.Equal("当前无媒体播放", state.Title);
        Assert.Equal("打开音乐或视频应用后将在此同步", state.Artist);
        Assert.Equal("Stopped", state.PlaybackStatus);
        Assert.Equal("play", state.PlayPauseIcon);
        Assert.Null(state.CoverHash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task ActiveSession_WithBlankTitle_FallsBackToUnknownTrack(string? blankTitle)
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, blankTitle!, "Artist A"));

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var state = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.True(state.HasActiveSession);
        Assert.Equal("未知曲目", state.Title);
        Assert.Equal("Artist A", state.Artist);
    }

    [Fact]
    public async Task Initialize_WithPlayingAndPausedSessions_SelectsPlayingSession()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-paused", "app.music.paused", MediaPlaybackStatus.Paused, "Paused Track", "Artist A"));
        backend.Sessions.Add(new MediaSessionInfo("session-playing", "app.music.playing", MediaPlaybackStatus.Playing, "Playing Track", "Artist B"));

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var state = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.True(state.HasActiveSession);
        Assert.Equal("app.music.playing", state.SourceAppId);
        Assert.Equal("Playing Track", state.Title);
        Assert.Equal("Artist B", state.Artist);
        Assert.Equal("Playing", state.PlaybackStatus);
        Assert.Equal("pause", state.PlayPauseIcon);
    }

    [Fact]
    public async Task Initialize_WithPausedAndStoppedSessions_SelectsPausedSession()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-stopped", "app.music.stopped", MediaPlaybackStatus.Stopped, "Stopped Track", "Artist X"));
        backend.Sessions.Add(new MediaSessionInfo("session-paused", "app.music.paused", MediaPlaybackStatus.Paused, "Paused Track", "Artist Y"));

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var state = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.True(state.HasActiveSession);
        Assert.Equal("app.music.paused", state.SourceAppId);
        Assert.Equal("Paused Track", state.Title);
        Assert.Equal("Paused", state.PlaybackStatus);
        Assert.Equal("play", state.PlayPauseIcon);
    }

    [Fact]
    public async Task Selection_WhenSamePriority_PreservesPreviouslySelectedPlayer_AntiFlapping()
    {
        var backend = new FakeMediaSessionBackend();
        var sessionA = new MediaSessionInfo("session-a", "app.a", MediaPlaybackStatus.Playing, "Track A", "Artist A");
        var sessionB = new MediaSessionInfo("session-b", "app.b", MediaPlaybackStatus.Playing, "Track B", "Artist B");

        backend.Sessions.Add(sessionA);
        backend.Sessions.Add(sessionB);

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var firstState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("app.a", firstState.SourceAppId);

        // System indicates current session is now B, but both A and B are still Playing.
        // Anti-flapping rule requires preserving previously selected player (A).
        backend.CurrentSessionId = "session-b";
        backend.TriggerSessionsChanged();

        var secondState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("app.a", secondState.SourceAppId);
    }

    [Fact]
    public async Task Selection_WhenPreviouslySelectedPlayerLeavesPriority_SelectsCurrentSession()
    {
        var backend = new FakeMediaSessionBackend();
        var sessionA = new MediaSessionInfo("session-a", "app.a", MediaPlaybackStatus.Playing, "Track A", "Artist A");
        var sessionB = new MediaSessionInfo("session-b", "app.b", MediaPlaybackStatus.Playing, "Track B", "Artist B");
        var sessionC = new MediaSessionInfo("session-c", "app.c", MediaPlaybackStatus.Playing, "Track C", "Artist C");

        backend.Sessions.AddRange(new[] { sessionA, sessionB, sessionC });

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var firstState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("app.a", firstState.SourceAppId);

        // Session A becomes Paused. Sessions B and C are still Playing.
        // System CurrentSessionId is session-c.
        backend.Sessions.Clear();
        backend.Sessions.Add(new MediaSessionInfo("session-a", "app.a", MediaPlaybackStatus.Paused, "Track A", "Artist A"));
        backend.Sessions.Add(sessionB);
        backend.Sessions.Add(sessionC);
        backend.CurrentSessionId = "session-c";

        backend.TriggerSessionsChanged();

        var secondState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("app.c", secondState.SourceAppId);
        Assert.Equal("Track C", secondState.Title);
        Assert.Equal("Playing", secondState.PlaybackStatus);
    }

    [Fact]
    public async Task Selection_WhenNoPreviousPlayerAndNoCurrentPlayer_SelectsByStableAlphabeticalOrder()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-z", "zeta.app", MediaPlaybackStatus.Playing, "Zeta Track", "Artist Z"));
        backend.Sessions.Add(new MediaSessionInfo("session-a", "alpha.app", MediaPlaybackStatus.Playing, "Alpha Track", "Artist A"));
        backend.CurrentSessionId = null;

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var state = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("alpha.app", state.SourceAppId);
        Assert.Equal("Alpha Track", state.Title);
    }
}
