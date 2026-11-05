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
        _hostContext = hostContext;
        _isStopped = false;
        _backend.SessionsChanged += OnSessionsChanged;

        UpdateAndPublishState();

        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        string? targetSessionId;
        lock (_lock)
        {
            targetSessionId = _selectedSessionId;
        }

        if (commandId is "play_pause" or "previous" or "next")
        {
            if (string.IsNullOrEmpty(targetSessionId))
            {
                return CommandResult.Fail("No active media session available.", "NO_ACTIVE_SESSION");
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
                return CommandResult.Fail("Playback operation was rejected by player.", "OPERATION_FAILED");
            }

            return CommandResult.Ok("Playback operation executed successfully.");
        }

        return CommandResult.Fail($"Unknown command: {commandId}", "COMMAND_NOT_FOUND");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _isStopped = true;
            _backend.SessionsChanged -= OnSessionsChanged;
        }
        return Task.CompletedTask;
    }

    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        UpdateAndPublishState();
    }

    private void UpdateAndPublishState()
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
                generation = Interlocked.Increment(ref _artworkGeneration);

                _hostContext.PublishState(new MediaPlaybackPluginState
                {
                    HasActiveSession = false,
                    SourceAppId = null,
                    Title = "当前无媒体播放",
                    Artist = "打开音乐或视频应用后将在此同步",
                    Album = string.Empty,
                    PlaybackStatus = "Stopped",
                    PlayPauseIcon = "play",
                    CoverHash = null
                });
                return;
            }

            var effectiveTitle = string.IsNullOrWhiteSpace(selectedSession.Title) ? "未知曲目" : selectedSession.Title;
            var newTrackKey = $"{selectedSession.SessionId}:{effectiveTitle}:{selectedSession.Artist}";
            if (newTrackKey != _currentTrackKey)
            {
                _currentTrackKey = newTrackKey;
                _currentCoverHash = null;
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

            _hostContext.PublishState(new MediaPlaybackPluginState
            {
                HasActiveSession = true,
                SourceAppId = selectedSession.SourceAppId,
                Title = effectiveTitle,
                Artist = selectedSession.Artist,
                Album = selectedSession.AlbumTitle ?? string.Empty,
                PlaybackStatus = statusStr,
                PlayPauseIcon = selectedSession.Status == MediaPlaybackStatus.Playing ? "pause" : "play",
                CoverHash = _currentCoverHash
            });
        }

        if (trackChanged && sessionIdForArtwork != null)
        {
            _ = FetchArtworkAsync(sessionIdForArtwork, generation);
        }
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

                var hash = _hostContext.RegisterResource(artwork.Bytes, artwork.ContentType);
                _currentCoverHash = hash;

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

                    _hostContext.PublishState(new MediaPlaybackPluginState
                    {
                        HasActiveSession = true,
                        SourceAppId = currentSession.SourceAppId,
                        Title = string.IsNullOrWhiteSpace(currentSession.Title) ? "未知曲目" : currentSession.Title,
                        Artist = currentSession.Artist,
                        Album = currentSession.AlbumTitle ?? string.Empty,
                        PlaybackStatus = statusStr,
                        PlayPauseIcon = currentSession.Status == MediaPlaybackStatus.Playing ? "pause" : "play",
                        CoverHash = _currentCoverHash
                    });
                }
            }
        }
        catch
        {
            // Ignore artwork fetch failures gracefully
        }
    }
}
