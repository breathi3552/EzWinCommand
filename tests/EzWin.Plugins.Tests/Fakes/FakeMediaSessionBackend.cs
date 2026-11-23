using EzWin.Plugin.MediaPlayback.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeMediaSessionBackend : IMediaSessionBackend
{
    public event EventHandler? SessionsChanged;

    public bool IsStarted { get; private set; }
    public bool IsStopped { get; private set; }
    public bool IsDisposed { get; private set; }

    public List<MediaSessionInfo> Sessions { get; set; } = new();
    public string? CurrentSessionId { get; set; }
    public Dictionary<string, MediaArtworkData?> Artworks { get; } = new();

    public List<string> PlayPauseCalls { get; } = new();
    public List<string> SkipPreviousCalls { get; } = new();
    public List<string> SkipNextCalls { get; } = new();

    public bool PlayPauseResult { get; set; } = true;
    public bool SkipPreviousResult { get; set; } = true;
    public bool SkipNextResult { get; set; } = true;

    public void Start()
    {
        IsStarted = true;
    }

    public void Stop()
    {
        IsStopped = true;
    }

    public IReadOnlyList<MediaSessionInfo> GetSessions()
    {
        return Sessions.ToList();
    }

    public string? GetCurrentSessionId() => CurrentSessionId;

    public Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        Artworks.TryGetValue(sessionId, out var artwork);
        return Task.FromResult(artwork);
    }

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        PlayPauseCalls.Add(sessionId);
        return Task.FromResult(PlayPauseResult);
    }

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        SkipPreviousCalls.Add(sessionId);
        return Task.FromResult(SkipPreviousResult);
    }

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        SkipNextCalls.Add(sessionId);
        return Task.FromResult(SkipNextResult);
    }

    public void TriggerSessionsChanged()
    {
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}
