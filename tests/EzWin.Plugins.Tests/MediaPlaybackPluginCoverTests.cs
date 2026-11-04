using System.Security.Cryptography;
using EzWin.Plugin.MediaPlayback;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginCoverTests
{
    [Fact]
    public async Task Artwork_Under5MiB_IsRegisteredAndPublishedInState()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Song 1", "Artist 1"));

        var dummyBytes = new byte[1024];
        new Random(42).NextBytes(dummyBytes);

        using var sha256 = SHA256.Create();
        var expectedHash = Convert.ToHexString(sha256.ComputeHash(dummyBytes)).ToLowerInvariant();

        backend.ArtworkProvider = _ => Task.FromResult<MediaArtworkData?>(new MediaArtworkData(dummyBytes, "image/jpeg"));

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        // Wait briefly for background artwork registration
        await Task.Delay(50);

        Assert.Single(hostContext.RegisteredResources);
        var registered = hostContext.RegisteredResources[0];
        Assert.Equal("image/jpeg", registered.ContentType);
        Assert.Equal(expectedHash, registered.Hash);

        var latestState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal(expectedHash, latestState.CoverHash);
    }

    [Fact]
    public async Task Artwork_Over5MiB_IsIgnored_WithoutErrorOrFault()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Huge Song", "Artist Huge"));

        // 5 MiB + 100 bytes
        var oversizedBytes = new byte[5 * 1024 * 1024 + 100];
        backend.ArtworkProvider = _ => Task.FromResult<MediaArtworkData?>(new MediaArtworkData(oversizedBytes, "image/png"));

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        await Task.Delay(50);

        Assert.Empty(hostContext.RegisteredResources);
        Assert.Empty(hostContext.ReportedFaults);

        var latestState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Null(latestState.CoverHash);
    }

    [Fact]
    public async Task Artwork_LateArrivingFromPreviousTrack_IsDiscarded_DoesNotOverwriteNewTrack()
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Track 1", "Artist 1"));

        var track1Tcs = new TaskCompletionSource<MediaArtworkData?>();
        var track2Bytes = new byte[512];
        new Random(99).NextBytes(track2Bytes);
        using var sha256 = SHA256.Create();
        var track2Hash = Convert.ToHexString(sha256.ComputeHash(track2Bytes)).ToLowerInvariant();

        backend.ArtworkProvider = sessionId =>
        {
            var session = backend.Sessions.FirstOrDefault(s => s.SessionId == sessionId);
            if (session?.Title == "Track 1")
            {
                return track1Tcs.Task;
            }
            if (session?.Title == "Track 2")
            {
                return Task.FromResult<MediaArtworkData?>(new MediaArtworkData(track2Bytes, "image/png"));
            }
            return Task.FromResult<MediaArtworkData?>(null);
        };

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        // 1. Initialize with Track 1 (artwork pending in track1Tcs)
        await plugin.InitializeAsync(hostContext, CancellationToken.None);
        await Task.Delay(20);

        var track1InitialState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("Track 1", track1InitialState.Title);
        Assert.Null(track1InitialState.CoverHash);

        // 2. Track changes to Track 2 before Track 1 artwork finishes
        backend.Sessions.Clear();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Track 2", "Artist 2"));
        backend.TriggerSessionsChanged();

        await Task.Delay(50);

        var track2State = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("Track 2", track2State.Title);
        Assert.Equal(track2Hash, track2State.CoverHash);

        // 3. Track 1 delayed artwork finally arrives!
        var track1DelayedBytes = new byte[256];
        new Random(11).NextBytes(track1DelayedBytes);
        track1Tcs.SetResult(new MediaArtworkData(track1DelayedBytes, "image/jpeg"));

        await Task.Delay(50);

        // 4. Assert that Track 1 artwork was discarded and did not overwrite Track 2
        var finalState = Assert.IsType<MediaPlaybackPluginState>(hostContext.PublishedStates.Last());
        Assert.Equal("Track 2", finalState.Title);
        Assert.Equal(track2Hash, finalState.CoverHash);
    }
}
