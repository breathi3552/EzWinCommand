using EzWin.Plugin.MediaPlayback.Internal;

namespace EzWin.Plugins.Tests.Fakes;

internal sealed class FakeMediaSessionBackend : IMediaSessionBackend
{
    public event EventHandler? SessionsChanged;
    public List<MediaSessionInfo> Sessions { get; } = [];
    public string? CurrentSessionId { get; set; }
    public List<(string Operation, string Session)> Requests { get; } = [];
    public bool AcceptTransport { get; set; } = true;
    public bool IsListening { get; private set; }
    public Func<string, CancellationToken, Task<MediaArtworkData?>>? ReadArtwork { get; set; }

    public void Start() => IsListening = true;

    public Task StopAsync()
    {
        IsListening = false;
        return Task.CompletedTask;
    }

    public Task<bool> RefreshAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    public MediaSessionSnapshot GetSnapshot() => new(Sessions, CurrentSessionId);

    public Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken) =>
        ReadArtwork?.Invoke(sessionId, cancellationToken) ?? Task.FromResult<MediaArtworkData?>(null);

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken) => Transport("toggle", sessionId);
    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken) => Transport("previous", sessionId);
    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken) => Transport("next", sessionId);

    public void NotifyChange() => SessionsChanged?.Invoke(this, EventArgs.Empty);

    private Task<bool> Transport(string operation, string sessionId)
    {
        Requests.Add((operation, sessionId));
        return Task.FromResult(AcceptTransport);
    }
}
