using EzWin.Plugin.MediaPlayback.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeMediaSessionBackend : IMediaSessionBackend
{
    public List<MediaSessionInfo> Sessions { get; set; } = new();
    public string? CurrentSessionId { get; set; }

    public Func<string, Task<MediaArtworkData?>>? ArtworkProvider { get; set; }
    public Func<string, Task<bool>>? PlayPauseHandler { get; set; }
    public Func<string, Task<bool>>? PreviousHandler { get; set; }
    public Func<string, Task<bool>>? NextHandler { get; set; }

    public event EventHandler? SessionsChanged;

    public void TriggerSessionsChanged()
    {
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<MediaSessionInfo> GetSessions() => Sessions.ToList();

    public string? GetCurrentSessionId() => CurrentSessionId;

    public Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (ArtworkProvider != null)
        {
            return ArtworkProvider(sessionId);
        }
        return Task.FromResult<MediaArtworkData?>(null);
    }

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (PlayPauseHandler != null)
        {
            return PlayPauseHandler(sessionId);
        }
        return Task.FromResult(true);
    }

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (PreviousHandler != null)
        {
            return PreviousHandler(sessionId);
        }
        return Task.FromResult(true);
    }

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (NextHandler != null)
        {
            return NextHandler(sessionId);
        }
        return Task.FromResult(true);
    }

    public void Dispose() { }
}
