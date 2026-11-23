namespace EzWin.Plugin.MediaPlayback.Internal;

public class FallbackMediaSessionBackend : IMediaSessionBackend
{
    public event EventHandler? SessionsChanged
    {
        add { }
        remove { }
    }
    public void Start() { }
    public void Stop() { }

    public IReadOnlyList<MediaSessionInfo> GetSessions() => Array.Empty<MediaSessionInfo>();

    public string? GetCurrentSessionId() => null;

    public Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult<MediaArtworkData?>(null);

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public void Dispose() { }
}
