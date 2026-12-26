using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Windows.Foundation;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using NativeSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using NativeStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace EzWin.Plugin.MediaPlayback.Internal;

[SupportedOSPlatform("windows10.0.17763")]
public sealed class WindowsMediaSessionBackend : IMediaSessionBackend
{
    private const ulong MaxThumbnailBytes = 5 * 1024 * 1024;
    private readonly object _gate = new();
    private Run? _run;
    private ReadModel _model = ReadModel.Empty;

    public event EventHandler? SessionsChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_run is not null) return;
            var run = new Run();
            _run = run;
            run.Work = Task.Run(() => ListenAsync(run));
        }
    }

    public async Task StopAsync()
    {
        Run? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
            _model = ReadModel.Empty;
        }
        if (run is null) return;
        await run.Lifetime.CancelAsync().ConfigureAwait(false);
        try { await run.Work.ConfigureAwait(false); }
        finally { run.Lifetime.Dispose(); }
    }

    public MediaSessionSnapshot GetSnapshot() => Volatile.Read(ref _model).Snapshot;

    public async Task<bool> RefreshAsync(CancellationToken cancellationToken)
    {
        Task<bool> update;
        lock (_gate)
        {
            if (_run is not { } run) return false;
            run.Refresh ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            update = run.Refresh.Task;
            run.Signal();
        }
        try { return await update.WaitAsync(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
    }

    private async Task ListenAsync(Run run)
    {
        var cancellation = run.Lifetime.Token;
        int retryDelay = 250;
        int nextId = 0;
        long nextArtworkVersion = 0;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var sessions = new Dictionary<NativeSession, Session>();
                Manager? manager = null;
                try
                {
                    manager = await WithinDeadlineAsync(Manager.RequestAsync(), 2, cancellation).ConfigureAwait(false);
                    manager.SessionsChanged += ManagerChanged;
                    manager.CurrentSessionChanged += CurrentChanged;
                    while (true)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var refresh = TakeRefresh(run);
                        try
                        {
                            var live = manager.GetSessions();
                            if (sessions.Count > 0)
                            {
                                foreach (var removed in sessions.Keys.Where(session => !live.Contains(session)).ToArray())
                                {
                                    sessions[removed].Unsubscribe();
                                    sessions.Remove(removed);
                                }
                            }
                            foreach (var native in live)
                            {
                                if (sessions.ContainsKey(native)) continue;
                                var session = new Session(native, (++nextId).ToString(System.Globalization.CultureInfo.InvariantCulture), run);
                                sessions.Add(native, session);
                                session.Subscribe();
                            }

                            var current = manager.GetCurrentSession();
                            var state = new List<MediaSessionInfo>(sessions.Count);
                            var sources = new Dictionary<string, Source>(sessions.Count, StringComparer.Ordinal);
                            foreach (var session in sessions.Values)
                            {
                                try
                                {
                                    if (session.TakeMetadataChange() || refresh is not null)
                                        await session.ReadMetadataAsync(++nextArtworkVersion, cancellation).ConfigureAwait(false);
                                    if (session.ReadPlayback() is not { } info) continue;
                                    state.Add(info);
                                    sources.Add(info.SessionId, new Source(session, session.Thumbnail));
                                }
                                catch (Exception ex) when (IsPlatformFailure(ex))
                                {
                                    // A player may close while Windows is enumerating it. Other sessions remain usable.
                                    System.Diagnostics.Trace.TraceWarning("GSMTC session update failed (0x{0:X8}).", ex.HResult);
                                }
                            }

                            string? currentId = current is not null && sessions.TryGetValue(current, out var active) ? active.Id : null;
                            Publish(run, new ReadModel(new MediaSessionSnapshot(state, currentId), sources));
                            refresh?.TrySetResult(true);
                            retryDelay = 250;
                        }
                        finally
                        {
                            refresh?.TrySetResult(false);
                        }
                        // No periodic reads when GSMTC is healthy. Only OS events, explicit refresh or a command wake this loop.
                        await run.Changes.Reader.ReadAsync(cancellation).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (IsPlatformFailure(ex))
                {
                    Publish(run, new ReadModel(new MediaSessionSnapshot(Array.Empty<MediaSessionInfo>(), null, ex), ReadModel.Empty.Sources));
                    TakeRefresh(run)?.TrySetResult(false);
                }
                finally
                {
                    foreach (var session in sessions.Values) session.Unsubscribe();
                    if (manager is not null)
                    {
                        TryUnsubscribe(() => manager.SessionsChanged -= ManagerChanged);
                        TryUnsubscribe(() => manager.CurrentSessionChanged -= CurrentChanged);
                    }
                }

                await Task.Delay(retryDelay, cancellation).ConfigureAwait(false);
                retryDelay = Math.Min(retryDelay * 2, 30_000);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            TakeRefresh(run)?.TrySetResult(false);
        }

        void ManagerChanged(Manager sender, Windows.Media.Control.SessionsChangedEventArgs args) => run.Signal();
        void CurrentChanged(Manager sender, Windows.Media.Control.CurrentSessionChangedEventArgs args) => run.Signal();
    }

    private TaskCompletionSource<bool>? TakeRefresh(Run run)
    {
        lock (_gate)
        {
            var refresh = run.Refresh;
            run.Refresh = null;
            return refresh;
        }
    }

    private void Publish(Run run, ReadModel model)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_run, run)) return;
            Volatile.Write(ref _model, model);
        }
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (!Volatile.Read(ref _model).Sources.TryGetValue(sessionId, out var source) || source.Thumbnail is not { } thumbnail)
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = await WithinDeadlineAsync(thumbnail.OpenReadAsync(), 2, cancellationToken).ConfigureAwait(false);
        var size = stream.Size;
        if (size is 0 or > MaxThumbnailBytes) return null;
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        uint length = await WithinDeadlineAsync((IAsyncOperation<uint>)reader.LoadAsync((uint)size), 2, cancellationToken).ConfigureAwait(false);
        if (length != size) return null;
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        var contentType = GetContentType(stream.ContentType, bytes);
        return contentType is null ? null : new MediaArtworkData(bytes, contentType);
    }

    private static string? GetContentType(string? contentType, ReadOnlySpan<byte> bytes)
    {
        if (contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true) return contentType;
        if (bytes is [0xff, 0xd8, 0xff, ..]) return "image/jpeg";
        if (bytes.Length > 1 && bytes[0] == 0x89 && bytes[1..].StartsWith("PNG\r\n\u001a\n"u8)) return "image/png";
        if (bytes.StartsWith("GIF8"u8)) return "image/gif";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8)) return "image/webp";
        return null;
    }

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(sessionId, static session =>
        {
            var playback = session.GetPlaybackInfo();
            if (playback.Controls.IsPlayPauseToggleEnabled) return session.TryTogglePlayPauseAsync();
            return playback.PlaybackStatus == NativeStatus.Playing ? session.TryPauseAsync() : session.TryPlayAsync();
        }, false, cancellationToken);

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(sessionId, static session => session.TrySkipPreviousAsync(), true, cancellationToken);

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(sessionId, static session => session.TrySkipNextAsync(), true, cancellationToken);

    private async Task<bool> ExecuteAsync(string sessionId, Func<NativeSession, IAsyncOperation<bool>> action,
        bool refreshMetadata, CancellationToken cancellationToken)
    {
        if (!Volatile.Read(ref _model).Sources.TryGetValue(sessionId, out var source)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (!await WithinDeadlineAsync(action(source.Session.Native), 3, cancellationToken).ConfigureAwait(false)) return false;
        if (refreshMetadata) source.Session.InvalidateMetadata();
        lock (_gate) _run?.Signal();
        return true;
    }

    private static async Task<T> WithinDeadlineAsync<T>(IAsyncOperation<T> operation, int seconds, CancellationToken parent)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(parent);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            var result = await operation.AsTask(deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            operation.Close();
            return result;
        }
        catch (OperationCanceledException) when (!parent.IsCancellationRequested)
        {
            if (deadline.IsCancellationRequested)
                throw new TimeoutException("The GSMTC operation exceeded its deadline.");
            throw new InvalidOperationException("Windows canceled the GSMTC operation.");
        }
    }

    private static bool IsPlatformFailure(Exception ex) => ex is COMException or TimeoutException or InvalidOperationException or
        UnauthorizedAccessException or TypeInitializationException or PlatformNotSupportedException or FileNotFoundException;

    private static void TryUnsubscribe(Action action)
    {
        try { action(); }
        catch (Exception ex) when (IsPlatformFailure(ex))
        {
            System.Diagnostics.Trace.TraceWarning("GSMTC subscription cleanup failed (0x{0:X8}).", ex.HResult);
        }
    }

    private sealed class Run
    {
        public readonly CancellationTokenSource Lifetime = new();
        public readonly Channel<byte> Changes = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropWrite
        });
        public Task Work = Task.CompletedTask;
        public TaskCompletionSource<bool>? Refresh;
        public void Signal() => Changes.Writer.TryWrite(0);
    }

    private sealed class Session(NativeSession native, string id, Run run)
    {
        private int _metadataDirty = 1;
        private string? _title, _artist, _album;
        private long _artworkVersion;
        public NativeSession Native => native;
        public string Id => id;
        public IRandomAccessStreamReference? Thumbnail { get; private set; }

        public void Subscribe()
        {
            native.PlaybackInfoChanged += PlaybackChanged;
            native.MediaPropertiesChanged += MetadataChanged;
        }

        public void Unsubscribe()
        {
            TryUnsubscribe(() => native.PlaybackInfoChanged -= PlaybackChanged);
            TryUnsubscribe(() => native.MediaPropertiesChanged -= MetadataChanged);
        }

        public bool TakeMetadataChange() => Interlocked.Exchange(ref _metadataDirty, 0) != 0;

        public async Task ReadMetadataAsync(long version, CancellationToken cancellationToken)
        {
            _artworkVersion = version;
            _title = _artist = _album = null;
            Thumbnail = null;
            try
            {
                var properties = await WithinDeadlineAsync(native.TryGetMediaPropertiesAsync(), 1, cancellationToken).ConfigureAwait(false);
                if (properties is null) return;
                _title = properties.Title;
                _artist = properties.Artist;
                _album = properties.AlbumTitle;
                Thumbnail = properties.Thumbnail;
            }
            catch (Exception ex) when (IsPlatformFailure(ex))
            {
                System.Diagnostics.Trace.TraceWarning("GSMTC media properties unavailable (0x{0:X8}).", ex.HResult);
            }
        }

        public MediaSessionInfo? ReadPlayback()
        {
            var playback = native.GetPlaybackInfo();
            if (playback is null) return null;
            var status = playback.PlaybackStatus switch
            {
                NativeStatus.Playing => MediaPlaybackStatus.Playing,
                NativeStatus.Paused => MediaPlaybackStatus.Paused,
                NativeStatus.Stopped => MediaPlaybackStatus.Stopped,
                NativeStatus.Opened => MediaPlaybackStatus.Opened,
                NativeStatus.Changing => MediaPlaybackStatus.Changing,
                NativeStatus.Closed => MediaPlaybackStatus.Closed,
                _ => MediaPlaybackStatus.None
            };
            var controls = playback.Controls;
            return new MediaSessionInfo(id, native.SourceAppUserModelId, status, _title, _artist, _album,
                controls.IsPlayEnabled || controls.IsPlayPauseToggleEnabled,
                controls.IsPauseEnabled || controls.IsPlayPauseToggleEnabled,
                controls.IsNextEnabled, controls.IsPreviousEnabled) { ArtworkVersion = _artworkVersion };
        }

        private void PlaybackChanged(NativeSession sender, Windows.Media.Control.PlaybackInfoChangedEventArgs args) => run.Signal();

        public void InvalidateMetadata() => Interlocked.Exchange(ref _metadataDirty, 1);

        private void MetadataChanged(NativeSession sender, Windows.Media.Control.MediaPropertiesChangedEventArgs args)
        {
            InvalidateMetadata();
            run.Signal();
        }
    }

    private sealed record Source(Session Session, IRandomAccessStreamReference? Thumbnail);
    private sealed record ReadModel(MediaSessionSnapshot Snapshot, IReadOnlyDictionary<string, Source> Sources)
    {
        public static readonly ReadModel Empty = new(new MediaSessionSnapshot(Array.Empty<MediaSessionInfo>(), null), new Dictionary<string, Source>());
    }
}
