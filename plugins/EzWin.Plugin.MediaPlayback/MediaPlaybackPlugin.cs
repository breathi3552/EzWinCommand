using System.Runtime.InteropServices;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.MediaPlayback;

public class MediaPlaybackPlugin : IPlugin
{
    private const int MaxArtworkBytes = 5 * 1024 * 1024; // 5 MiB

    private readonly IMediaSessionBackend _backend;
    private readonly object _lock = new();

    private IPluginHostContext? _hostContext;
    private string? _selectedSessionId;
    private string? _currentTrackKey;
    private string? _currentCoverHash;
    private long _artworkGeneration = 0;
    private bool _isStopped;
    private MediaPlaybackPluginState? _lastPublishedState;
    private string? _lastPublishedArtworkHash;

    public MediaPlaybackPlugin() : this(CreateDefaultBackend())
    {
    }

    private static IMediaSessionBackend CreateDefaultBackend()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                return new WindowsMediaSessionBackend();
            }
            catch
            {
                return new FallbackMediaSessionBackend();
            }
        }
        return new FallbackMediaSessionBackend();
    }

    public MediaPlaybackPlugin(IMediaSessionBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "play_pause",
                    Title = "播放/暂停",
                    Description = "切换当前媒体播放/暂停状态"
                },
                new()
                {
                    Id = "previous",
                    Title = "上一首",
                    Description = "切换到上一首曲目"
                },
                new()
                {
                    Id = "next",
                    Title = "下一首",
                    Description = "切换到下一首曲目"
                },
                new()
                {
                    Id = "refresh",
                    Title = "刷新",
                    Description = "重新读取当前系统媒体播放会话与曲目状态"
                }
            },
            Ui = new UiDescriptor
            {
                Root = new ColumnNode
                {
                    Children = new List<UiNode>
                    {
                        new RowNode
                        {
                            Children = new List<UiNode>
                            {
                                new ImageNode
                                {
                                    Source = "$state.coverHash",
                                    Icon = "music",
                                    Size = "md"
                                },
                                new ColumnNode
                                {
                                    Children = new List<UiNode>
                                    {
                                        new TextNode
                                        {
                                            Value = "$state.title",
                                            Variant = "title"
                                        },
                                        new TextNode
                                        {
                                            Value = "$state.artist",
                                            Variant = "caption"
                                        }
                                    }
                                }
                            }
                        },
                        new RowNode
                        {
                            Justify = "space-around",
                            Children = new List<UiNode>
                            {
                                new ButtonNode
                                {
                                    Icon = "skip-prev",
                                    Command = "previous"
                                },
                                new ButtonNode
                                {
                                    Icon = "$state.playPauseIcon",
                                    Command = "play_pause",
                                    Variant = "primary"
                                },
                                new ButtonNode
                                {
                                    Icon = "skip-next",
                                    Command = "next"
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _hostContext = hostContext;
            _isStopped = false;
            _backend.SessionsChanged -= OnSessionsChanged;
            _backend.SessionsChanged += OnSessionsChanged;
            _backend.Start();
        }

        UpdateAndPublishState(forcePublish: true);

        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        if (commandId == "refresh")
        {
            UpdateAndPublishState(forcePublish: true);
            return CommandResult.Ok("媒体播放状态已刷新。");
        }

        string? targetSessionId;
        lock (_lock)
        {
            targetSessionId = _selectedSessionId;
        }

        if (commandId is "play_pause" or "previous" or "next")
        {
            if (string.IsNullOrEmpty(targetSessionId))
            {
                return CommandResult.Fail("当前无活跃的媒体会话。", "NO_ACTIVE_SESSION");
            }

            bool success = commandId switch
            {
                "play_pause" => await _backend.TryPlayPauseAsync(targetSessionId, cancellationToken),
                "previous" => await _backend.TrySkipPreviousAsync(targetSessionId, cancellationToken),
                "next" => await _backend.TrySkipNextAsync(targetSessionId, cancellationToken),
                _ => false
            };

            if (!success)
            {
                return CommandResult.Fail("播放器拒绝了该操作。", "OPERATION_FAILED");
            }

            return CommandResult.Ok("媒体播放操作执行成功。");
        }

        return CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _isStopped = true;
            _backend.SessionsChanged -= OnSessionsChanged;
            _backend.Stop();
        }
        return Task.CompletedTask;
    }


    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        UpdateAndPublishState();
    }

    private void UpdateAndPublishState(bool forcePublish = false)
    {
        MediaSessionInfo? selectedSession;
        long generation;
        bool trackChanged = false;
        string? sessionIdForArtwork = null;

        lock (_lock)
        {
            if (_isStopped || _hostContext == null) return;

            var sessions = _backend.GetSessions();
            var currentSessionId = _backend.GetCurrentSessionId();

            selectedSession = SelectSession(sessions, currentSessionId, _selectedSessionId);
            _selectedSessionId = selectedSession?.SessionId;

            if (selectedSession == null)
            {
                _currentTrackKey = null;
                _currentCoverHash = null;
                _lastPublishedArtworkHash = null;
                generation = Interlocked.Increment(ref _artworkGeneration);

                var emptyState = new MediaPlaybackPluginState
                {
                    HasActiveSession = false,
                    SourceAppId = null,
                    Title = "当前无媒体播放",
                    Artist = "打开音乐或视频应用后将在此同步",
                    Album = string.Empty,
                    PlaybackStatus = "Stopped",
                    PlayPauseIcon = "play",
                    IsPlaying = false,
                    CanPlay = false,
                    CanPause = false,
                    CanGoNext = false,
                    CanGoPrevious = false,
                    CoverHash = null
                };

                if (forcePublish || !AreStatesEqual(_lastPublishedState, emptyState))
                {
                    _lastPublishedState = emptyState;
                    _hostContext.PublishState(emptyState);
                }
                return;
            }

            var effectiveTitle = string.IsNullOrWhiteSpace(selectedSession.Title) ? "未知曲目" : selectedSession.Title;
            var newTrackKey = $"{selectedSession.SessionId}:{effectiveTitle}:{selectedSession.Artist}";
            if (newTrackKey != _currentTrackKey)
            {
                _currentTrackKey = newTrackKey;
                _currentCoverHash = null;
                _lastPublishedArtworkHash = null;
                trackChanged = true;
                generation = Interlocked.Increment(ref _artworkGeneration);
                sessionIdForArtwork = selectedSession.SessionId;
            }
            else if (forcePublish && _currentCoverHash == null)
            {
                trackChanged = true;
                generation = Interlocked.Increment(ref _artworkGeneration);
                sessionIdForArtwork = selectedSession.SessionId;
            }
            else
            {
                generation = _artworkGeneration;
            }

            var statusStr = selectedSession.Status switch
            {
                MediaPlaybackStatus.Playing => "Playing",
                MediaPlaybackStatus.Paused => "Paused",
                MediaPlaybackStatus.Stopped => "Stopped",
                _ => "None"
            };

            var newState = new MediaPlaybackPluginState
            {
                HasActiveSession = true,
                SourceAppId = selectedSession.SourceAppId,
                Title = effectiveTitle,
                Artist = selectedSession.Artist,
                Album = selectedSession.AlbumTitle ?? string.Empty,
                PlaybackStatus = statusStr,
                PlayPauseIcon = selectedSession.Status == MediaPlaybackStatus.Playing ? "pause" : "play",
                IsPlaying = selectedSession.Status == MediaPlaybackStatus.Playing,
                CanPlay = selectedSession.CanPlay,
                CanPause = selectedSession.CanPause,
                CanGoNext = selectedSession.CanGoNext,
                CanGoPrevious = selectedSession.CanGoPrevious,
                CoverHash = _currentCoverHash
            };

            if (forcePublish || !AreStatesEqual(_lastPublishedState, newState))
            {
                _lastPublishedState = newState;
                _hostContext.PublishState(newState);
            }
        }

        if (trackChanged && sessionIdForArtwork != null)
        {
            _ = FetchArtworkAsync(sessionIdForArtwork, generation);
        }
    }

    private static bool AreStatesEqual(MediaPlaybackPluginState? a, MediaPlaybackPluginState b)
    {
        if (a == null) return false;
        return a.HasActiveSession == b.HasActiveSession &&
               string.Equals(a.SourceAppId, b.SourceAppId, StringComparison.Ordinal) &&
               string.Equals(a.Title, b.Title, StringComparison.Ordinal) &&
               string.Equals(a.Artist, b.Artist, StringComparison.Ordinal) &&
               string.Equals(a.Album, b.Album, StringComparison.Ordinal) &&
               string.Equals(a.PlaybackStatus, b.PlaybackStatus, StringComparison.Ordinal) &&
               string.Equals(a.PlayPauseIcon, b.PlayPauseIcon, StringComparison.Ordinal) &&
               string.Equals(a.CoverHash, b.CoverHash, StringComparison.Ordinal) &&
               a.IsPlaying == b.IsPlaying &&
               a.CanPlay == b.CanPlay &&
               a.CanPause == b.CanPause &&
               a.CanGoNext == b.CanGoNext &&
               a.CanGoPrevious == b.CanGoPrevious;
    }

    private static MediaSessionInfo? SelectSession(
        IReadOnlyList<MediaSessionInfo> sessions,
        string? currentSessionId,
        string? previousSelectedId)
    {
        var playing = sessions.Where(s => s.Status == MediaPlaybackStatus.Playing).ToList();
        var paused = sessions.Where(s => s.Status == MediaPlaybackStatus.Paused).ToList();
        var stopped = sessions.Where(s => s.Status == MediaPlaybackStatus.Stopped).ToList();

        var pool = playing.Count > 0 ? playing : (paused.Count > 0 ? paused : (stopped.Count > 0 ? stopped : null));
        if (pool == null || pool.Count == 0)
        {
            return null;
        }

        // 1. Anti-flapping: preserve previous selection if it is in the highest priority pool
        if (previousSelectedId != null)
        {
            var match = pool.FirstOrDefault(s => s.SessionId == previousSelectedId);
            if (match != null)
            {
                return match;
            }
        }

        // 2. Select system Current session if it is in the pool
        if (currentSessionId != null)
        {
            var match = pool.FirstOrDefault(s => s.SessionId == currentSessionId);
            if (match != null)
            {
                return match;
            }
        }

        // 3. Stable alphabetical ordering by SourceAppId (or SessionId)
        return pool.OrderBy(s => s.SourceAppId ?? s.SessionId, StringComparer.Ordinal).First();
    }

    private async Task FetchArtworkAsync(string sessionId, long generation)
    {
        try
        {
            var artwork = await _backend.ReadArtworkAsync(sessionId);
            if (artwork == null || artwork.Bytes == null || artwork.Bytes.Length == 0)
            {
                return;
            }

            if (artwork.Bytes.Length > MaxArtworkBytes)
            {
                // Exceeds 5 MiB: ignore cover without error
                return;
            }

            lock (_lock)
            {
                // Anti-late cover: ensure generation is still matching
                if (_isStopped || _artworkGeneration != generation || _hostContext == null)
                {
                    return;
                }

                using var sha256 = System.Security.Cryptography.SHA256.Create();
                var hash = Convert.ToHexString(sha256.ComputeHash(artwork.Bytes)).ToLowerInvariant();
                if (_lastPublishedArtworkHash != hash)
                {
                    _currentCoverHash = _hostContext.RegisterResource(artwork.Bytes, artwork.ContentType);
                    _lastPublishedArtworkHash = hash;
                }

                // Re-publish state with updated coverHash
                var sessions = _backend.GetSessions();
                var currentSession = sessions.FirstOrDefault(s => s.SessionId == _selectedSessionId);
                if (currentSession != null)
                {
                    var statusStr = currentSession.Status switch
                    {
                        MediaPlaybackStatus.Playing => "Playing",
                        MediaPlaybackStatus.Paused => "Paused",
                        MediaPlaybackStatus.Stopped => "Stopped",
                        _ => "None"
                    };

                    var newState = new MediaPlaybackPluginState
                    {
                        HasActiveSession = true,
                        SourceAppId = currentSession.SourceAppId,
                        Title = string.IsNullOrWhiteSpace(currentSession.Title) ? "未知曲目" : currentSession.Title,
                        Artist = currentSession.Artist,
                        Album = currentSession.AlbumTitle ?? string.Empty,
                        PlaybackStatus = statusStr,
                        PlayPauseIcon = currentSession.Status == MediaPlaybackStatus.Playing ? "pause" : "play",
                        IsPlaying = currentSession.Status == MediaPlaybackStatus.Playing,
                        CanPlay = currentSession.CanPlay,
                        CanPause = currentSession.CanPause,
                        CanGoNext = currentSession.CanGoNext,
                        CanGoPrevious = currentSession.CanGoPrevious,
                        CoverHash = _currentCoverHash
                    };

                    if (!AreStatesEqual(_lastPublishedState, newState))
                    {
                        _lastPublishedState = newState;
                        _hostContext.PublishState(newState);
                    }
                }
            }
        }
        catch
        {
            // Ignore artwork fetch failures gracefully
        }
    }
}
