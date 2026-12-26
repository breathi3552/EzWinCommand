using EzWin.Plugin.MediaPlayback;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.PluginAbstractions;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginTests
{
    private readonly FakeMediaSessionBackend _windows = new();
    private readonly TestPluginHostContext _host = new();

    [Theory]
    [InlineData("play_pause", "toggle", true, true, null)]
    [InlineData("previous", "previous", true, true, null)]
    [InlineData("next", "next", true, true, null)]
    [InlineData("play_pause", "toggle", true, false, "OPERATION_FAILED")]
    [InlineData("play_pause", "toggle", false, false, "NO_ACTIVE_SESSION")]
    [InlineData("previous", "previous", false, false, "NO_ACTIVE_SESSION")]
    [InlineData("next", "next", false, false, "NO_ACTIVE_SESSION")]
    public async Task Transport_reports_what_the_selected_player_can_do(
        string command, string operation, bool active, bool accepts, string? error)
    {
        if (active) _windows.Sessions.Add(Track("active", MediaPlaybackStatus.Playing));
        _windows.AcceptTransport = accepts;
        var plugin = await StartAsync();

        var result = await plugin.ExecuteAsync(command, null, default);

        Assert.Equal(error is null, result.Success);
        Assert.Equal(error, result.ErrorCode);
        Assert.Equal(active, _host.State.GetProperty("hasActiveSession").GetBoolean());
        if (active) Assert.Equal((operation, "active"), Assert.Single(_windows.Requests));
        else Assert.Empty(_windows.Requests);
    }

    [Fact]
    public async Task Playing_session_wins_but_an_equal_priority_session_does_not_steal_controls()
    {
        _windows.Sessions.AddRange([Track("video", MediaPlaybackStatus.Paused), Track("radio", MediaPlaybackStatus.Playing)]);
        _windows.CurrentSessionId = "video";
        var plugin = await StartAsync();
        Assert.Equal(("radio track", "Test Artist", "Playing"), TrackState());
        var publications = _host.PublicationCount;

        _windows.Sessions[0] = Track("video", MediaPlaybackStatus.Playing);
        _windows.NotifyChange();
        await plugin.ExecuteAsync("next", null, default);
        Assert.Equal(publications, _host.PublicationCount);
        Assert.Equal(("next", "radio"), Assert.Single(_windows.Requests));

        _windows.Sessions[1] = Track("radio", MediaPlaybackStatus.Paused);
        _windows.NotifyChange();
        Assert.Equal(("video track", "Test Artist", "Playing"), TrackState());
        await plugin.ExecuteAsync("previous", null, default);
        Assert.Equal(("previous", "video"), _windows.Requests[1]);
    }

    [Theory]
    [InlineData(5 * 1024 * 1024, true)]
    [InlineData(5 * 1024 * 1024 + 1, false)]
    public async Task Artwork_is_exposed_as_a_host_resource_only_within_the_size_limit(int size, bool permitted)
    {
        var bytes = new byte[size];
        bytes[0] = 0x7f;
        _windows.Sessions.Add(Track("radio", MediaPlaybackStatus.Playing));
        _windows.ReadArtwork = (_, _) => Task.FromResult<MediaArtworkData?>(new(bytes, "image/png"));

        await StartAsync();

        var cover = _host.State.GetProperty("coverHash").GetString();
        if (permitted)
        {
            var resource = Assert.Single(_host.Resources);
            Assert.Equal(resource.Reference, cover);
            Assert.Equal("image/png", resource.ContentType);
            Assert.Equal(bytes, resource.Bytes);
        }
        else
        {
            Assert.Null(cover);
            Assert.Empty(_host.Resources);
        }
    }

    [Fact]
    public async Task Artwork_from_an_old_track_cannot_overwrite_the_current_cover()
    {
        var late = new TaskCompletionSource<MediaArtworkData?>();
        _windows.ReadArtwork = (id, _) => id == "old"
            ? late.Task : Task.FromResult<MediaArtworkData?>(new([2], "image/png"));
        _windows.Sessions.Add(Track("old", MediaPlaybackStatus.Playing));
        await StartAsync();

        _windows.Sessions[0] = Track("new", MediaPlaybackStatus.Playing);
        _windows.NotifyChange();
        var current = Assert.Single(_host.Resources);
        // Complete the old OS task on the thread pool, where its unscheduled continuation can run inline.
        await Task.Run(() => late.SetResult(new([1], "image/png")));

        Assert.Equal(("new track", "Test Artist", "Playing"), TrackState());
        Assert.Equal(current.Reference, _host.State.GetProperty("coverHash").GetString());
        Assert.Equal(new byte[] { 2 }, Assert.Single(_host.Resources).Bytes);
    }

    [Fact]
    public async Task Stopping_releases_the_player_and_suppresses_late_OS_events()
    {
        var plugin = await StartAsync();
        _windows.Sessions.Add(Track("first", MediaPlaybackStatus.Playing));
        _windows.NotifyChange();
        Assert.Equal("first track", TrackState().Title);
        var publications = _host.PublicationCount;

        await plugin.StopAsync(default);
        _windows.Sessions[0] = Track("late", MediaPlaybackStatus.Playing);
        _windows.NotifyChange();

        Assert.False(_windows.IsListening);
        Assert.Equal(publications, _host.PublicationCount);
    }

    private static MediaSessionInfo Track(string id, MediaPlaybackStatus status) =>
        new(id, $"{id}.exe", status, $"{id} track", "Test Artist");

    private (string? Title, string? Artist, string? Status) TrackState() => (_host.State.GetProperty("title").GetString(),
        _host.State.GetProperty("artist").GetString(), _host.State.GetProperty("playbackStatus").GetString());

    private async Task<IPlugin> StartAsync()
    {
        IPlugin plugin = new MediaPlaybackPlugin(_windows);
        await plugin.InitializeAsync(_host, default);
        return plugin;
    }
}
