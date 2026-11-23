namespace EzWin.Plugin.MediaPlayback.Internal;

public enum MediaPlaybackStatus
{
    None = 0,
    Closed = 1,
    Opened = 2,
    Changing = 3,
    Stopped = 4,
    Playing = 5,
    Paused = 6
}

public record MediaSessionInfo(
    string SessionId,
    string? SourceAppId,
    MediaPlaybackStatus Status,
    string? Title,
    string? Artist,
    string? AlbumTitle = null,
    bool CanPlay = true,
    bool CanPause = true,
    bool CanGoNext = true,
    bool CanGoPrevious = true
);

public record MediaArtworkData(byte[] Bytes, string ContentType);

public interface IMediaSessionBackend : IDisposable
{
    event EventHandler? SessionsChanged;
    void Start();
    void Stop();

    IReadOnlyList<MediaSessionInfo> GetSessions();
    string? GetCurrentSessionId();
    Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default);
}
