using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace EzWin.Plugin.MediaPlayback.Internal;

[SupportedOSPlatform("windows")]
public class WindowsMediaSessionBackend : IMediaSessionBackend
{
    private const int MaxThumbnailBytes = 5 * 1024 * 1024;

    private readonly object _lock = new();
    private IntPtr _managerPtr = IntPtr.Zero;
    private Timer? _debounceTimer;
    private bool _isDisposed;
    private bool _isStarted;

    private long _currentSessionChangedToken;
    private long _sessionsChangedToken;
    private long _playbackInfoChangedToken;
    private long _mediaPropertiesChangedToken;
    private long _timelinePropertiesChangedToken;

    private bool _managerEventsSubscribed;
    private bool _sessionEventsSubscribed;
    private IntPtr _boundSessionPtr = IntPtr.Zero;

    private NativeMediaEventHandler? _nativeHandler;
    private IntPtr _pCurrentSessionChangedHandler;
    private IntPtr _pSessionsChangedHandler;
    private IntPtr _pPlaybackInfoChangedHandler;
    private IntPtr _pMediaPropertiesChangedHandler;
    private IntPtr _pTimelinePropertiesChangedHandler;

    public event EventHandler? SessionsChanged;

    public WindowsMediaSessionBackend()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        try
        {
            _ = NativeMethods.RoInitialize(1 /* RO_INIT_MULTITHREADED */);
            InitManager();
        }
        catch
        {
            // Fallback gracefully on headless or unsupported systems
            _managerPtr = IntPtr.Zero;
        }
    }

    private void InitManager()
    {
        string className = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
        int hr = NativeMethods.WindowsCreateString(className, className.Length, out IntPtr hstring);
        if (hr != 0 || hstring == IntPtr.Zero) return;

        try
        {
            Guid staticsIid = new("2050c4ee-11a0-57de-aed7-c97c70338245");
            hr = NativeMethods.RoGetActivationFactory(hstring, ref staticsIid, out object factoryObj);
            if (hr != 0 || factoryObj == null) return;

            var statics = (IGlobalSystemMediaTransportControlsSessionManagerStatics)factoryObj;
            hr = statics.RequestAsync(out IntPtr asyncOpPtr);
            if (hr != 0 || asyncOpPtr == IntPtr.Zero) return;

            try
            {
                if (WaitForAsyncOperation(asyncOpPtr, 2000))
                {
                    IntPtr vtable = Marshal.ReadIntPtr(asyncOpPtr);
                    IntPtr getResultsPtr = Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size);
                    var getResults = Marshal.GetDelegateForFunctionPointer<GetResultsDelegate>(getResultsPtr);
                    hr = getResults(asyncOpPtr, out IntPtr managerPtr);
                    if (hr == 0 && managerPtr != IntPtr.Zero)
                    {
                        _managerPtr = managerPtr;
                    }
                }
            }
            finally
            {
                Marshal.Release(asyncOpPtr);
            }
        }
        finally
        {
            NativeMethods.WindowsDeleteString(hstring);
        }
    }

    public IReadOnlyList<MediaSessionInfo> GetSessions()
    {
        lock (_lock)
        {
            if (_managerPtr == IntPtr.Zero || _isDisposed)
            {
                return Array.Empty<MediaSessionInfo>();
            }

            try
            {
                var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
                int hr = manager.GetSessions(out IntPtr vectorViewPtr);
                if (hr != 0 || vectorViewPtr == IntPtr.Zero)
                {
                    return Array.Empty<MediaSessionInfo>();
                }

                try
                {
                    var vectorView = (IVectorView)Marshal.GetObjectForIUnknown(vectorViewPtr);
                    vectorView.GetSize(out uint size);

                    var list = new List<MediaSessionInfo>((int)size);
                    for (uint i = 0; i < size; i++)
                    {
                        hr = vectorView.GetAt(i, out IntPtr sessionPtr);
                        if (hr == 0 && sessionPtr != IntPtr.Zero)
                        {
                            try
                            {
                                var info = ReadSessionInfo(sessionPtr);
                                if (info != null)
                                {
                                    list.Add(info);
                                }
                            }
                            finally
                            {
                                Marshal.Release(sessionPtr);
                            }
                        }
                    }
                    return list;
                }
                finally
                {
                    Marshal.Release(vectorViewPtr);
                }
            }
            catch
            {
                return Array.Empty<MediaSessionInfo>();
            }
        }
    }

    public string? GetCurrentSessionId()
    {
        lock (_lock)
        {
            if (_managerPtr == IntPtr.Zero || _isDisposed)
            {
                return null;
            }

            try
            {
                var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
                int hr = manager.GetCurrentSession(out IntPtr sessionPtr);
                if (hr != 0 || sessionPtr == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(sessionPtr);
                    hr = session.GetSourceAppUserModelId(out IntPtr hstring);
                    if (hr == 0 && hstring != IntPtr.Zero)
                    {
                        try
                        {
                            return ReadHString(hstring);
                        }
                        finally
                        {
                            NativeMethods.WindowsDeleteString(hstring);
                        }
                    }
                }
                finally
                {
                    Marshal.Release(sessionPtr);
                }
            }
            catch { }

            return null;
        }
    }

    public async Task<MediaArtworkData?> ReadArtworkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        IntPtr sessionPtr = IntPtr.Zero;
        lock (_lock)
        {
            if (_managerPtr == IntPtr.Zero || _isDisposed) return null;
            sessionPtr = FindSessionPtr_NoLock(sessionId);
        }

        if (sessionPtr == IntPtr.Zero) return null;

        try
        {
            var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(sessionPtr);
            int hr = session.TryGetMediaPropertiesAsync(out IntPtr asyncOpPtr);
            if (hr != 0 || asyncOpPtr == IntPtr.Zero) return null;

            IntPtr propsPtr = IntPtr.Zero;
            try
            {
                if (await WaitForAsyncOperationAsync(asyncOpPtr, cancellationToken).ConfigureAwait(false))
                {
                    IntPtr vtable = Marshal.ReadIntPtr(asyncOpPtr);
                    IntPtr getResultsPtr = Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size);
                    var getResults = Marshal.GetDelegateForFunctionPointer<GetResultsDelegate>(getResultsPtr);
                    hr = getResults(asyncOpPtr, out propsPtr);
                }
            }
            finally
            {
                Marshal.Release(asyncOpPtr);
            }

            if (hr != 0 || propsPtr == IntPtr.Zero) return null;

            try
            {
                var props = (IGlobalSystemMediaTransportControlsSessionMediaProperties)Marshal.GetObjectForIUnknown(propsPtr);
                hr = props.GetThumbnail(out IntPtr streamRefPtr);
                if (hr != 0 || streamRefPtr == IntPtr.Zero) return null;

                try
                {
                    return await ReadThumbnailStreamAsync(streamRefPtr, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    Marshal.Release(streamRefPtr);
                }
            }
            finally
            {
                Marshal.Release(propsPtr);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.Release(sessionPtr);
        }
    }

    public Task<bool> TryPlayPauseAsync(string sessionId, CancellationToken cancellationToken = default)
        => ExecuteSessionCommandAsync(sessionId, (IGlobalSystemMediaTransportControlsSession session, out IntPtr asyncOp) => session.TryTogglePlayPauseAsync(out asyncOp), cancellationToken);

    public Task<bool> TrySkipPreviousAsync(string sessionId, CancellationToken cancellationToken = default)
        => ExecuteSessionCommandAsync(sessionId, (IGlobalSystemMediaTransportControlsSession session, out IntPtr asyncOp) => session.TrySkipPreviousAsync(out asyncOp), cancellationToken);

    public Task<bool> TrySkipNextAsync(string sessionId, CancellationToken cancellationToken = default)
        => ExecuteSessionCommandAsync(sessionId, (IGlobalSystemMediaTransportControlsSession session, out IntPtr asyncOp) => session.TrySkipNextAsync(out asyncOp), cancellationToken);

    private delegate int SessionCommandDelegate(IGlobalSystemMediaTransportControlsSession session, out IntPtr asyncOp);

    private async Task<bool> ExecuteSessionCommandAsync(
        string sessionId,
        SessionCommandDelegate commandInvoker,
        CancellationToken cancellationToken)
    {
        IntPtr sessionPtr = IntPtr.Zero;
        lock (_lock)
        {
            if (_managerPtr == IntPtr.Zero || _isDisposed) return false;
            sessionPtr = FindSessionPtr_NoLock(sessionId);
        }

        if (sessionPtr == IntPtr.Zero) return false;

        try
        {
            var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(sessionPtr);
            int hr = commandInvoker(session, out IntPtr asyncOpPtr);
            if (hr != 0 || asyncOpPtr == IntPtr.Zero) return false;

            try
            {
                if (await WaitForAsyncOperationAsync(asyncOpPtr, cancellationToken).ConfigureAwait(false))
                {
                    IntPtr vtable = Marshal.ReadIntPtr(asyncOpPtr);
                    IntPtr getResultsPtr = Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size);
                    var getResults = Marshal.GetDelegateForFunctionPointer<GetBooleanResultsDelegate>(getResultsPtr);
                    hr = getResults(asyncOpPtr, out byte result);
                    return hr == 0 && result != 0;
                }
                return false;
            }
            finally
            {
                Marshal.Release(asyncOpPtr);
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.Release(sessionPtr);
        }
    }

    private IntPtr FindSessionPtr_NoLock(string sessionId)
    {
        if (_managerPtr == IntPtr.Zero) return IntPtr.Zero;

        try
        {
            var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
            int hr = manager.GetSessions(out IntPtr vectorViewPtr);
            if (hr != 0 || vectorViewPtr == IntPtr.Zero) return IntPtr.Zero;

            try
            {
                var vectorView = (IVectorView)Marshal.GetObjectForIUnknown(vectorViewPtr);
                vectorView.GetSize(out uint size);

                for (uint i = 0; i < size; i++)
                {
                    hr = vectorView.GetAt(i, out IntPtr sessionPtr);
                    if (hr == 0 && sessionPtr != IntPtr.Zero)
                    {
                        var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(sessionPtr);
                        hr = session.GetSourceAppUserModelId(out IntPtr hstring);
                        if (hr == 0 && hstring != IntPtr.Zero)
                        {
                            string? currentId = ReadHString(hstring);
                            NativeMethods.WindowsDeleteString(hstring);

                            if (string.Equals(currentId, sessionId, StringComparison.OrdinalIgnoreCase))
                            {
                                return sessionPtr; // Caller must release
                            }
                        }
                        Marshal.Release(sessionPtr);
                    }
                }
            }
            finally
            {
                Marshal.Release(vectorViewPtr);
            }
        }
        catch { }

        return IntPtr.Zero;
    }

    private MediaSessionInfo? ReadSessionInfo(IntPtr sessionPtr)
    {
        var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(sessionPtr);
        int hr = session.GetSourceAppUserModelId(out IntPtr hstring);
        string? sourceAppId = null;
        if (hr == 0 && hstring != IntPtr.Zero)
        {
            sourceAppId = ReadHString(hstring);
            NativeMethods.WindowsDeleteString(hstring);
        }

        if (string.IsNullOrEmpty(sourceAppId)) return null;

        var status = MediaPlaybackStatus.None;
        hr = session.GetPlaybackInfo(out IntPtr playbackInfoPtr);
        if (hr == 0 && playbackInfoPtr != IntPtr.Zero)
        {
            try
            {
                var playbackInfo = (IGlobalSystemMediaTransportControlsSessionPlaybackInfo)Marshal.GetObjectForIUnknown(playbackInfoPtr);
                playbackInfo.GetPlaybackStatus(out int rawStatus);
                status = rawStatus switch
                {
                    3 => MediaPlaybackStatus.Stopped,
                    4 => MediaPlaybackStatus.Playing,
                    5 => MediaPlaybackStatus.Paused,
                    1 or 2 => MediaPlaybackStatus.Opened,
                    _ => MediaPlaybackStatus.None
                };
            }
            finally
            {
                Marshal.Release(playbackInfoPtr);
            }
        }

        string? title = null;
        string? artist = null;
        string? albumTitle = null;

        hr = session.TryGetMediaPropertiesAsync(out IntPtr asyncOpPtr);
        if (hr == 0 && asyncOpPtr != IntPtr.Zero)
        {
            try
            {
                if (WaitForAsyncOperation(asyncOpPtr, 1000))
                {
                    IntPtr vtable = Marshal.ReadIntPtr(asyncOpPtr);
                    IntPtr getResultsPtr = Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size);
                    var getResults = Marshal.GetDelegateForFunctionPointer<GetResultsDelegate>(getResultsPtr);
                    hr = getResults(asyncOpPtr, out IntPtr propsPtr);
                    if (hr == 0 && propsPtr != IntPtr.Zero)
                    {
                        try
                        {
                            var props = (IGlobalSystemMediaTransportControlsSessionMediaProperties)Marshal.GetObjectForIUnknown(propsPtr);

                            if (props.GetTitle(out IntPtr titleHString) == 0 && titleHString != IntPtr.Zero)
                            {
                                title = ReadHString(titleHString);
                                NativeMethods.WindowsDeleteString(titleHString);
                            }

                            if (props.GetArtist(out IntPtr artistHString) == 0 && artistHString != IntPtr.Zero)
                            {
                                artist = ReadHString(artistHString);
                                NativeMethods.WindowsDeleteString(artistHString);
                            }

                            if (props.GetAlbumTitle(out IntPtr albumHString) == 0 && albumHString != IntPtr.Zero)
                            {
                                albumTitle = ReadHString(albumHString);
                                NativeMethods.WindowsDeleteString(albumHString);
                            }
                        }
                        finally
                        {
                            Marshal.Release(propsPtr);
                        }
                    }
                }
            }
            finally
            {
                Marshal.Release(asyncOpPtr);
            }
        }

        return new MediaSessionInfo(
            SessionId: sourceAppId,
            SourceAppId: sourceAppId,
            Status: status,
            Title: title,
            Artist: artist,
            AlbumTitle: albumTitle
        );
    }

    private static async Task<MediaArtworkData?> ReadThumbnailStreamAsync(IntPtr streamRefPtr, CancellationToken cancellationToken)
    {
        var streamRef = (IRandomAccessStreamReference)Marshal.GetObjectForIUnknown(streamRefPtr);
        int hr = streamRef.OpenReadAsync(out IntPtr asyncOpPtr);
        if (hr != 0 || asyncOpPtr == IntPtr.Zero) return null;

        IntPtr streamPtr = IntPtr.Zero;
        try
        {
            if (await WaitForAsyncOperationAsync(asyncOpPtr, cancellationToken).ConfigureAwait(false))
            {
                IntPtr vtable = Marshal.ReadIntPtr(asyncOpPtr);
                IntPtr getResultsPtr = Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size);
                var getResults = Marshal.GetDelegateForFunctionPointer<GetResultsDelegate>(getResultsPtr);
                hr = getResults(asyncOpPtr, out streamPtr);
            }
        }
        finally
        {
            Marshal.Release(asyncOpPtr);
        }

        if (hr != 0 || streamPtr == IntPtr.Zero) return null;

        try
        {
            var stream = (IRandomAccessStreamWithContentType)Marshal.GetObjectForIUnknown(streamPtr);
            stream.GetSize(out ulong size);
            if (size == 0 || size > MaxThumbnailBytes) return null;

            string contentType = "image/jpeg";
            if (stream.GetContentType(out IntPtr ctHString) == 0 && ctHString != IntPtr.Zero)
            {
                var ct = ReadHString(ctHString);
                NativeMethods.WindowsDeleteString(ctHString);
                if (!string.IsNullOrWhiteSpace(ct)) contentType = ct;
            }

            var buffer = new byte[size];
            var inputStream = (IInputStream)Marshal.GetObjectForIUnknown(streamPtr);

            // Read via IBuffer
            var bufferFactory = GetBufferFactory();
            if (bufferFactory == null) return null;

            hr = bufferFactory.Create((uint)size, out IntPtr ibufferPtr);
            if (hr != 0 || ibufferPtr == IntPtr.Zero) return null;

            try
            {
                hr = inputStream.ReadAsync(ibufferPtr, (uint)size, 0 /* InputStreamOptions.None */, out IntPtr readOpPtr);
                if (hr != 0 || readOpPtr == IntPtr.Zero) return null;

                try
                {
                    if (await WaitForAsyncOperationAsync(readOpPtr, cancellationToken).ConfigureAwait(false))
                    {
                        var byteAccess = (IBufferByteAccess)Marshal.GetObjectForIUnknown(ibufferPtr);
                        byteAccess.Buffer(out IntPtr dataPtr);
                        if (dataPtr != IntPtr.Zero)
                        {
                            Marshal.Copy(dataPtr, buffer, 0, (int)size);
                            return new MediaArtworkData(buffer, contentType);
                        }
                    }
                }
                finally
                {
                    Marshal.Release(readOpPtr);
                }
            }
            finally
            {
                Marshal.Release(ibufferPtr);
            }

            return null;
        }
        finally
        {
            Marshal.Release(streamPtr);
        }
    }

    private static IBufferFactory? GetBufferFactory()
    {
        try
        {
            string className = "Windows.Storage.Streams.Buffer";
            int hr = NativeMethods.WindowsCreateString(className, className.Length, out IntPtr hstring);
            if (hr != 0 || hstring == IntPtr.Zero) return null;

            try
            {
                Guid iid = new("718fcb86-dd63-4876-ab90-a92489da48a2");
                hr = NativeMethods.RoGetActivationFactory(hstring, ref iid, out object factory);
                if (hr == 0 && factory is IBufferFactory bf) return bf;
            }
            finally
            {
                NativeMethods.WindowsDeleteString(hstring);
            }
        }
        catch { }

        return null;
    }

    private static bool WaitForAsyncOperation(IntPtr asyncOpPtr, int timeoutMs)
    {
        var asyncInfo = (IAsyncInfo)Marshal.GetObjectForIUnknown(asyncOpPtr);
        var start = Environment.TickCount64;
        while (Environment.TickCount64 - start < timeoutMs)
        {
            asyncInfo.GetStatus(out int status);
            if (status == 1 /* Completed */) return true;
            if (status is 2 or 3 /* Canceled or Error */) return false;
            Thread.Sleep(10);
        }
        return false;
    }

    private static async Task<bool> WaitForAsyncOperationAsync(IntPtr asyncOpPtr, CancellationToken cancellationToken)
    {
        var asyncInfo = (IAsyncInfo)Marshal.GetObjectForIUnknown(asyncOpPtr);
        var start = Environment.TickCount64;
        while (!cancellationToken.IsCancellationRequested && Environment.TickCount64 - start < 3000)
        {
            asyncInfo.GetStatus(out int status);
            if (status == 1 /* Completed */) return true;
            if (status is 2 or 3 /* Canceled or Error */) return false;
            await Task.Delay(15, cancellationToken).ConfigureAwait(false);
        }
        return false;
    }

    private static string? ReadHString(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero) return null;
        IntPtr rawBuffer = NativeMethods.WindowsGetStringRawBuffer(hstring, out uint length);
        if (rawBuffer == IntPtr.Zero || length == 0) return string.Empty;
        return Marshal.PtrToStringUni(rawBuffer, (int)length);
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_isDisposed) return;
            _isStarted = true;
            if (_debounceTimer == null)
            {
                _debounceTimer = new Timer(OnDebounceTimerFired, null, Timeout.Infinite, Timeout.Infinite);
            }
            if (_managerPtr == IntPtr.Zero)
            {
                InitManager();
            }
            SubscribeEvents_NoLock();
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _isStarted = false;
            UnsubscribeEvents_NoLock();
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_isDisposed) return;
            _isDisposed = true;

            Stop();

            _debounceTimer?.Dispose();
            _debounceTimer = null;

            if (_managerPtr != IntPtr.Zero)
            {
                Marshal.Release(_managerPtr);
                _managerPtr = IntPtr.Zero;
            }
        }
    }

    internal void OnNativeEventFired()
    {
        lock (_lock)
        {
            if (_isDisposed || !_isStarted) return;
            _debounceTimer?.Change(100, Timeout.Infinite);
        }
    }

    private void OnDebounceTimerFired(object? state)
    {
        lock (_lock)
        {
            if (_isDisposed || !_isStarted) return;
            BindCurrentSessionEvents_NoLock();
        }

        try
        {
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    private void SubscribeEvents_NoLock()
    {
        if (_managerPtr == IntPtr.Zero || _managerEventsSubscribed) return;

        try
        {
            var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
            _nativeHandler = new NativeMediaEventHandler(this);

            _pCurrentSessionChangedHandler = Marshal.GetComInterfaceForObject(
                _nativeHandler, typeof(ITypedEventHandler_CurrentSessionChanged));
            int hr = manager.add_CurrentSessionChanged(_pCurrentSessionChangedHandler, out _currentSessionChangedToken);

            _pSessionsChangedHandler = Marshal.GetComInterfaceForObject(
                _nativeHandler, typeof(ITypedEventHandler_SessionsChanged));
            hr = manager.add_SessionsChanged(_pSessionsChangedHandler, out _sessionsChangedToken);

            _managerEventsSubscribed = true;

            BindCurrentSessionEvents_NoLock();
        }
        catch
        {
            // Fallback gracefully on environments where COM events are restricted
        }
    }

    private void UnsubscribeEvents_NoLock()
    {
        UnbindCurrentSessionEvents_NoLock();

        if (_managerEventsSubscribed && _managerPtr != IntPtr.Zero)
        {
            try
            {
                var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
                if (_currentSessionChangedToken != 0)
                {
                    manager.remove_CurrentSessionChanged(_currentSessionChangedToken);
                    _currentSessionChangedToken = 0;
                }
                if (_sessionsChangedToken != 0)
                {
                    manager.remove_SessionsChanged(_sessionsChangedToken);
                    _sessionsChangedToken = 0;
                }
            }
            catch { }

            if (_pCurrentSessionChangedHandler != IntPtr.Zero)
            {
                Marshal.Release(_pCurrentSessionChangedHandler);
                _pCurrentSessionChangedHandler = IntPtr.Zero;
            }
            if (_pSessionsChangedHandler != IntPtr.Zero)
            {
                Marshal.Release(_pSessionsChangedHandler);
                _pSessionsChangedHandler = IntPtr.Zero;
            }

            _managerEventsSubscribed = false;
        }

        _nativeHandler = null;
    }

    private void BindCurrentSessionEvents_NoLock()
    {
        if (_managerPtr == IntPtr.Zero || !_isStarted) return;

        UnbindCurrentSessionEvents_NoLock();

        try
        {
            var manager = (IGlobalSystemMediaTransportControlsSessionManager)Marshal.GetObjectForIUnknown(_managerPtr);
            int hr = manager.GetCurrentSession(out IntPtr sessionPtr);
            if (hr != 0 || sessionPtr == IntPtr.Zero) return;

            _boundSessionPtr = sessionPtr;
            if (_nativeHandler == null)
            {
                _nativeHandler = new NativeMediaEventHandler(this);
            }

            var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(_boundSessionPtr);

            _pPlaybackInfoChangedHandler = Marshal.GetComInterfaceForObject(
                _nativeHandler, typeof(ITypedEventHandler_PlaybackInfoChanged));
            hr = session.add_PlaybackInfoChanged(_pPlaybackInfoChangedHandler, out _playbackInfoChangedToken);

            _pMediaPropertiesChangedHandler = Marshal.GetComInterfaceForObject(
                _nativeHandler, typeof(ITypedEventHandler_MediaPropertiesChanged));
            hr = session.add_MediaPropertiesChanged(_pMediaPropertiesChangedHandler, out _mediaPropertiesChangedToken);

            _pTimelinePropertiesChangedHandler = Marshal.GetComInterfaceForObject(
                _nativeHandler, typeof(ITypedEventHandler_TimelinePropertiesChanged));
            hr = session.add_TimelinePropertiesChanged(_pTimelinePropertiesChangedHandler, out _timelinePropertiesChangedToken);

            _sessionEventsSubscribed = true;
        }
        catch { }
    }

    private void UnbindCurrentSessionEvents_NoLock()
    {
        if (_sessionEventsSubscribed && _boundSessionPtr != IntPtr.Zero)
        {
            try
            {
                var session = (IGlobalSystemMediaTransportControlsSession)Marshal.GetObjectForIUnknown(_boundSessionPtr);
                if (_playbackInfoChangedToken != 0)
                {
                    session.remove_PlaybackInfoChanged(_playbackInfoChangedToken);
                    _playbackInfoChangedToken = 0;
                }
                if (_mediaPropertiesChangedToken != 0)
                {
                    session.remove_MediaPropertiesChanged(_mediaPropertiesChangedToken);
                    _mediaPropertiesChangedToken = 0;
                }
                if (_timelinePropertiesChangedToken != 0)
                {
                    session.remove_TimelinePropertiesChanged(_timelinePropertiesChangedToken);
                    _timelinePropertiesChangedToken = 0;
                }
            }
            catch { }

            if (_pPlaybackInfoChangedHandler != IntPtr.Zero)
            {
                Marshal.Release(_pPlaybackInfoChangedHandler);
                _pPlaybackInfoChangedHandler = IntPtr.Zero;
            }
            if (_pMediaPropertiesChangedHandler != IntPtr.Zero)
            {
                Marshal.Release(_pMediaPropertiesChangedHandler);
                _pMediaPropertiesChangedHandler = IntPtr.Zero;
            }
            if (_pTimelinePropertiesChangedHandler != IntPtr.Zero)
            {
                Marshal.Release(_pTimelinePropertiesChangedHandler);
                _pTimelinePropertiesChangedHandler = IntPtr.Zero;
            }

            Marshal.Release(_boundSessionPtr);
            _boundSessionPtr = IntPtr.Zero;
            _sessionEventsSubscribed = false;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetResultsDelegate(IntPtr thisPtr, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetBooleanResultsDelegate(IntPtr thisPtr, out byte result);

    private static class NativeMethods
    {
        [DllImport("api-ms-win-core-winrt-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int RoInitialize(int initType);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, int length, out IntPtr hstring);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

        [DllImport("api-ms-win-core-winrt-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
    }
}

[ComImport]
[Guid("00000036-0000-0000-c000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAsyncInfo
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetId(out uint id);
    int GetStatus(out int status);
    int GetErrorCode(out int errorCode);
    int Cancel();
    int Close();
}

[ComImport]
[Guid("2050c4ee-11a0-57de-aed7-c97c70338245")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGlobalSystemMediaTransportControlsSessionManagerStatics
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int RequestAsync(out IntPtr asyncOp);
}

[ComImport]
[Guid("cace8eac-e86e-504a-ab31-5ff8ff1bce49")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGlobalSystemMediaTransportControlsSessionManager
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetCurrentSession(out IntPtr session);
    int GetSessions(out IntPtr sessionsVector);
    int add_CurrentSessionChanged(IntPtr handler, out long token);
    int remove_CurrentSessionChanged(long token);
    int add_SessionsChanged(IntPtr handler, out long token);
    int remove_SessionsChanged(long token);
}

[ComImport]
[Guid("bbe1fa4c-b0e3-4583-baef-1f1b2e483e56")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVectorView
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetAt(uint index, out IntPtr item);
    int GetSize(out uint size);
}

[ComImport]
[Guid("7148c835-9b14-5ae2-ab85-dc9b1c14e1a8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGlobalSystemMediaTransportControlsSession
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetSourceAppUserModelId(out IntPtr value);
    int TryGetMediaPropertiesAsync(out IntPtr operation);
    int GetTimelineProperties(out IntPtr result);
    int GetPlaybackInfo(out IntPtr result);
    int TryPlayAsync(out IntPtr operation);
    int TryPauseAsync(out IntPtr operation);
    int TryStopAsync(out IntPtr operation);
    int TryRecordAsync(out IntPtr operation);
    int TryFastForwardAsync(out IntPtr operation);
    int TryRewindAsync(out IntPtr operation);
    int TrySkipNextAsync(out IntPtr operation);
    int TrySkipPreviousAsync(out IntPtr operation);
    int TryChangeChannelUpAsync(out IntPtr operation);
    int TryChangeChannelDownAsync(out IntPtr operation);
    int TryTogglePlayPauseAsync(out IntPtr operation);
    int TryChangeAutoRepeatModeAsync(out IntPtr operation);
    int TryChangePlaybackRateAsync(double value, out IntPtr operation);
    int TryChangeShuffleActiveAsync(byte value, out IntPtr operation);
    int TryChangePlaybackPositionAsync(long position, out IntPtr operation);
    int add_TimelinePropertiesChanged(IntPtr handler, out long token);
    int remove_TimelinePropertiesChanged(long token);
    int add_PlaybackInfoChanged(IntPtr handler, out long token);
    int remove_PlaybackInfoChanged(long token);
    int add_MediaPropertiesChanged(IntPtr handler, out long token);
    int remove_MediaPropertiesChanged(long token);
}

[ComImport]
[Guid("97974bb0-860e-3c5e-9711-6bb640b829e8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITypedEventHandler_CurrentSessionChanged
{
    int Invoke(IntPtr sender, IntPtr args);
}

[ComImport]
[Guid("eaeddc05-b640-3183-b818-0338763dd23c")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITypedEventHandler_SessionsChanged
{
    int Invoke(IntPtr sender, IntPtr args);
}

[ComImport]
[Guid("1c6a4632-1635-3570-b34d-449cc5a940ee")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITypedEventHandler_PlaybackInfoChanged
{
    int Invoke(IntPtr sender, IntPtr args);
}

[ComImport]
[Guid("68d7abc3-194d-3b81-9dc1-7bcad0480581")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITypedEventHandler_MediaPropertiesChanged
{
    int Invoke(IntPtr sender, IntPtr args);
}

[ComImport]
[Guid("e953867c-e32e-34d1-8f41-312aa1ad94a4")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITypedEventHandler_TimelinePropertiesChanged
{
    int Invoke(IntPtr sender, IntPtr args);
}

[SupportedOSPlatform("windows")]
[ComVisible(true)]
internal sealed class NativeMediaEventHandler :
    ITypedEventHandler_CurrentSessionChanged,
    ITypedEventHandler_SessionsChanged,
    ITypedEventHandler_PlaybackInfoChanged,
    ITypedEventHandler_MediaPropertiesChanged,
    ITypedEventHandler_TimelinePropertiesChanged
{
    private readonly WindowsMediaSessionBackend _backend;

    public NativeMediaEventHandler(WindowsMediaSessionBackend backend)
    {
        _backend = backend;
    }

    public int Invoke(IntPtr sender, IntPtr args)
    {
        _backend.OnNativeEventFired();
        return 0; // S_OK
    }
}

[ComImport]
[Guid("94b4b6cf-e8ba-51ad-87a7-c10ade106127")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGlobalSystemMediaTransportControlsSessionPlaybackInfo
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetControls(out IntPtr value);
    int GetPlaybackStatus(out int value);
}

[ComImport]
[Guid("68856cf6-adb4-54b2-ac16-05837907acb6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGlobalSystemMediaTransportControlsSessionMediaProperties
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetTitle(out IntPtr value);
    int GetSubtitle(out IntPtr value);
    int GetAlbumArtist(out IntPtr value);
    int GetArtist(out IntPtr value);
    int GetAlbumTitle(out IntPtr value);
    int GetTrackNumber(out int value);
    int GetGenres(out IntPtr value);
    int GetAlbumTrackCount(out int value);
    int GetPlaybackType(out IntPtr value);
    int GetThumbnail(out IntPtr value);
}

[ComImport]
[Guid("33ee3134-1dd6-4e3a-8067-bd6f16045f16")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRandomAccessStreamReference
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int OpenReadAsync(out IntPtr operation);
}

[ComImport]
[Guid("cc254827-4b3d-438f-9232-10c76bc7e038")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRandomAccessStreamWithContentType
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int GetSize(out ulong value);
    int SetSize(ulong value);
    int GetInputStreamAt(ulong position, out IntPtr stream);
    int GetOutputStreamAt(ulong position, out IntPtr stream);
    int GetPosition(out ulong value);
    int Seek(ulong position);
    int CloneStream(out IntPtr stream);
    int GetCanRead(out byte value);
    int GetCanWrite(out byte value);
    int Close();
    int GetContentType(out IntPtr value);
}

[ComImport]
[Guid("905a0fe2-bc53-11df-8c49-001e4fc686da")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInputStream
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int ReadAsync(IntPtr buffer, uint count, uint options, out IntPtr operation);
}

[ComImport]
[Guid("718fcb86-dd63-4876-ab90-a92489da48a2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IBufferFactory
{
    void GetIids(out uint count, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);
    int Create(uint capacity, out IntPtr value);
}

[ComImport]
[Guid("905a0fe4-bc53-11df-8c49-001e4fc686da")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IBufferByteAccess
{
    int Buffer(out IntPtr value);
}
