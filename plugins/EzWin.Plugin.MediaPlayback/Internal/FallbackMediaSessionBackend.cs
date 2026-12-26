namespace EzWin.Plugin.MediaPlayback.Internal;

public class FallbackMediaSessionBackend : IMediaSessionBackend
{
    public event EventHandler? SessionsChanged
    {
        add { }
        remove { }
    }
    public void Start() { }
    public Task StopAsync() => Task.CompletedTask;
    public Task<bool> RefreshAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public MediaSessionSnapshot GetSnapshot() => new(Array.Empty<MediaSessionInfo>(), null);

    public Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult<MediaArtworkData?>(null);

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);
}
