using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.MediaPlayback;

public class MediaPlaybackPlugin : IPlugin
{
    private const int MaxArtworkBytes = 5 * 1024 * 1024;
    private readonly IMediaSessionBackend _backend;
    private readonly object _gate = new();
    private IPluginHostContext? _hostContext;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _artwork;
    private MediaSessionInfo? _selected;
    private MediaPlaybackPluginState? _lastState;
    private int? _lastFailure;

    public MediaPlaybackPlugin() : this(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)
        ? new WindowsMediaSessionBackend() : new FallbackMediaSessionBackend())
    {
    }

    public MediaPlaybackPlugin(IMediaSessionBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public PluginDescriptor Describe() => new()
    {
        Commands =
        [
            new() { Id = "play_pause", Title = "播放/暂停", Description = "切换当前媒体播放/暂停状态" },
            new() { Id = "previous", Title = "上一首", Description = "切换到上一首曲目" },
            new() { Id = "next", Title = "下一首", Description = "切换到下一首曲目" },
            new() { Id = "refresh", Title = "刷新", Description = "重新读取当前系统媒体播放会话与曲目状态" }
        ],
        Ui = new UiDescriptor
        {
            Root = new ColumnNode
            {
                Children =
                [
                    new RowNode
                    {
                        Children =
                        [
                            new ImageNode { Source = "$state.coverHash", Icon = "music", Size = "md" },
                            new ColumnNode
                            {
                                Children =
                                [
                                    new TextNode { Value = "$state.title", Variant = "title" },
                                    new TextNode { Value = "$state.artist", Variant = "caption" },
                                    new TextNode { Value = "$state.statusText", Variant = "badge" }
                                ]
                            }
                        ]
                    },
                    new RowNode
                    {
                        Justify = "space-around",
                        Children =
                        [
                            new ButtonNode { Icon = "skip-prev", Command = "previous", EnabledWhen = "$state.canGoPrevious" },
                            new ButtonNode { Icon = "$state.playPauseIcon", Command = "play_pause", Variant = "primary", EnabledWhen = "$state.canTogglePlayPause" },
                            new ButtonNode { Icon = "skip-next", Command = "next", EnabledWhen = "$state.canGoNext" }
                        ]
                    },
                    new ButtonNode { Label = "刷新媒体", Command = "refresh", Variant = "secondary" }
                ]
            }
        }
    };

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_lifetime is not null) return Task.CompletedTask;
            _hostContext = hostContext;
            _lifetime = new CancellationTokenSource();
            _backend.SessionsChanged += OnSessionsChanged;
            _backend.Start();
            ReadSnapshot();
        }
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        if (commandId is not ("refresh" or "play_pause" or "previous" or "next"))
            return CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND");

        string? sessionId;
        CancellationTokenSource command;
        lock (_gate)
        {
            if (_lifetime is not { } lifetime)
                return CommandResult.Fail("媒体插件未运行。", "MEDIA_UNAVAILABLE");
            sessionId = _selected?.SessionId;
            command = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        }

        using (command)
        {
            try
            {
                if (commandId == "refresh")
                {
                    if (!await _backend.RefreshAsync(command.Token).ConfigureAwait(false))
                        return CommandResult.Fail("暂时无法刷新 Windows 媒体状态。", "MEDIA_UNAVAILABLE");
                    lock (_gate)
                    {
                        command.Token.ThrowIfCancellationRequested();
                        ReadSnapshot();
                    }
                    return CommandResult.Ok("媒体播放状态已刷新。");
                }
                if (sessionId is null)
                    return CommandResult.Fail("当前无活跃的媒体会话。", "NO_ACTIVE_SESSION");

                bool accepted = await (commandId switch
                {
                    "play_pause" => _backend.TryPlayPauseAsync(sessionId, command.Token),
                    "previous" => _backend.TrySkipPreviousAsync(sessionId, command.Token),
                    _ => _backend.TrySkipNextAsync(sessionId, command.Token)
                }).ConfigureAwait(false);
                return accepted ? CommandResult.Ok("播放器已接受操作。") :
                    CommandResult.Fail("播放器拒绝了该操作。", "OPERATION_FAILED");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lock (_gate)
                    _hostContext?.ReportFault("Windows 媒体操作失败。", ex);
                return CommandResult.Fail("Windows 未能完成媒体操作。", "OPERATION_FAILED");
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? lifetime;
        CancellationTokenSource? artwork;
        lock (_gate)
        {
            lifetime = _lifetime;
            if (lifetime is null) return;
            _lifetime = null;
            _backend.SessionsChanged -= OnSessionsChanged;
            artwork = _artwork;
            _artwork = null;
            _hostContext = null;
            _selected = null;
            _lastState = null;
            _lastFailure = null;
        }

        using (lifetime)
        using (artwork)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await _backend.StopAsync().ConfigureAwait(false);
        }
    }

    private void OnSessionsChanged(object? sender, EventArgs args)
    {
        lock (_gate)
        {
            if (_lifetime is not null) ReadSnapshot();
        }
    }

    private void ReadSnapshot()
    {
        var snapshot = _backend.GetSnapshot();
        if (snapshot.Failure is { } failure && _lastFailure != failure.HResult)
            _hostContext!.ReportFault("Windows 媒体会话暂不可用，正在重连。", failure);
        _lastFailure = snapshot.Failure?.HResult;

        var previous = _selected;
        _selected = SelectSession(snapshot, previous?.SessionId);
        if (_selected is not { } selected)
        {
            CancelArtwork();
            PublishIfChanged(new MediaPlaybackPluginState
            {
                Title = "当前无媒体播放",
                Artist = "打开音乐或视频应用后将在此同步",
                Album = "",
                StatusText = snapshot.Failure is not null ? "Windows 媒体暂不可用，正在重连" :
                    snapshot.Sessions.Any(session => session.Status == MediaPlaybackStatus.Stopped) ? "已停止" : "无媒体会话",
                CanPlay = false,
                CanPause = false,
                CanGoNext = false,
                CanGoPrevious = false
            });
            return;
        }

        bool artworkChanged = previous is null || previous.SessionId != selected.SessionId || previous.Title != selected.Title ||
            previous.Artist != selected.Artist || previous.AlbumTitle != selected.AlbumTitle || previous.ArtworkVersion != selected.ArtworkVersion;
        bool playing = selected.Status == MediaPlaybackStatus.Playing;
        PublishIfChanged(new MediaPlaybackPluginState
        {
            HasActiveSession = true,
            SourceAppId = selected.SourceAppId,
            Title = string.IsNullOrWhiteSpace(selected.Title) ? "未知曲目" : selected.Title,
            Artist = selected.Artist,
            Album = selected.AlbumTitle ?? "",
            PlaybackStatus = selected.Status.ToString(),
            StatusText = playing ? "播放中" : "已暂停",
            PlayPauseIcon = playing ? "pause" : "play",
            IsPlaying = playing,
            CanPlay = selected.CanPlay,
            CanPause = selected.CanPause,
            CanGoNext = selected.CanGoNext,
            CanGoPrevious = selected.CanGoPrevious,
            CoverHash = artworkChanged ? null : _lastState?.CoverHash
        });

        if (!artworkChanged) return;
        CancelArtwork();
        _artwork = CancellationTokenSource.CreateLinkedTokenSource(_lifetime!.Token);
        _ = FetchArtworkAsync(selected.SessionId, _artwork.Token);
    }

    private static MediaSessionInfo? SelectSession(MediaSessionSnapshot snapshot, string? previousId)
    {
        MediaSessionInfo? selected = null;
        int best = 0;
        foreach (var candidate in snapshot.Sessions)
        {
            var priority = candidate.Status switch
            {
                MediaPlaybackStatus.Playing => 2,
                MediaPlaybackStatus.Paused => 1,
                _ => 0
            };
            if (priority == 0) continue;
            int score = priority * 3 + (candidate.SessionId == previousId ? 2 : candidate.SessionId == snapshot.CurrentSessionId ? 1 : 0);
            if (score > best || score == best && Compare(candidate, selected!) < 0)
            {
                selected = candidate;
                best = score;
            }
        }
        return selected;

        static int Compare(MediaSessionInfo a, MediaSessionInfo b)
        {
            int app = string.CompareOrdinal(a.SourceAppId, b.SourceAppId);
            return app == 0 ? string.CompareOrdinal(a.SessionId, b.SessionId) : app;
        }
    }

    private void PublishIfChanged(MediaPlaybackPluginState state)
    {
        if (_lastState == state) return;
        _hostContext!.PublishState(state);
        _lastState = state;
    }

    private void CancelArtwork()
    {
        if (_artwork is not { } artwork) return;
        _artwork = null;
        artwork.Cancel();
        artwork.Dispose();
    }

    private async Task FetchArtworkAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            var artwork = await _backend.ReadArtworkAsync(sessionId, cancellationToken).ConfigureAwait(false);
            if (artwork is null || artwork.Bytes.Length is 0 or > MaxArtworkBytes) return;
            lock (_gate)
            {
                if (cancellationToken.IsCancellationRequested || _hostContext is null || _lastState is not { } state) return;
                var hash = _hostContext.RegisterResource(artwork.Bytes, artwork.ContentType);
                PublishIfChanged(state with { CoverHash = hash });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (!cancellationToken.IsCancellationRequested)
                    _hostContext?.ReportFault("读取 Windows 媒体封面失败。", ex);
            }
        }
    }
}
