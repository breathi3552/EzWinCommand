using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EzWin.Plugin.AudioDevice.Internal.CoreAudio;

namespace EzWin.Plugin.AudioDevice.Internal;

[SupportedOSPlatform("windows")]
public class WindowsCoreAudioBackend : IAudioDeviceBackend
{
    private const int NoDefaultEndpoint = unchecked((int)0x80070490); // HRESULT_FROM_WIN32(ERROR_NOT_FOUND)
    private readonly object _lock = new();
    private IMMDeviceEnumerator? _enumerator;
    private NotificationClient? _notificationClient;
    private IAudioEndpointVolume? _currentVolume;
    private VolumeCallback? _volumeCallback;
    private string? _monitoredDefaultOutputId;
    private int _notificationQueued;
    private bool _isDisposed;

    public event EventHandler? StateChanged;

    public AudioSystemState GetCurrentState()
    {
        lock (_lock)
        {
            var enumerator = GetEnumerator();
            var defaultOut = GetDefaultId(enumerator, EDataFlow.eRender);
            var defaultIn = GetDefaultId(enumerator, EDataFlow.eCapture);
            var outputs = EnumDevices(enumerator, EDataFlow.eRender, defaultOut);
            var inputs = EnumDevices(enumerator, EDataFlow.eCapture, defaultIn);

            BindVolume(enumerator, defaultOut);
            float scalar = 0;
            bool muted = false;
            if (_currentVolume is { } volume)
            {
                Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out scalar));
                Marshal.ThrowExceptionForHR(volume.GetMute(out muted));
            }

            return new AudioSystemState(Math.Clamp((int)Math.Round(scalar * 100), 0, 100), muted,
                outputs, defaultOut, inputs, defaultIn);
        }
    }

    public void SetVolume(int volume)
    {
        lock (_lock)
        {
            var endpoint = GetDefaultVolume();
            var eventContext = Guid.Empty;
            Marshal.ThrowExceptionForHR(endpoint.SetMasterVolumeLevelScalar(volume / 100f, ref eventContext));
        }
    }

    public void SetMute(bool isMuted)
    {
        lock (_lock)
        {
            var endpoint = GetDefaultVolume();
            var eventContext = Guid.Empty;
            Marshal.ThrowExceptionForHR(endpoint.SetMute(isMuted, ref eventContext));
        }
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        lock (_lock)
        {
            var enumerator = GetEnumerator();
            Marshal.ThrowExceptionForHR(enumerator.GetDevice(endpointId, out var device));
            try
            {
                Marshal.ThrowExceptionForHR(device.GetState(out var state));
                if (state != DeviceState.Active)
                    throw new InvalidOperationException("The selected audio endpoint is no longer active.");
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
            PolicyConfigHelper.SetDefaultEndpoint(endpointId, roles);
        }
    }

    private IMMDeviceEnumerator GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_enumerator is { } existing) return existing;

        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            var callback = new NotificationClient(this);
            Marshal.ThrowExceptionForHR(enumerator.RegisterEndpointNotificationCallback(callback));
            _notificationClient = callback;
            _enumerator = enumerator;
            return enumerator;
        }
        catch
        {
            Marshal.ReleaseComObject(enumerator);
            throw;
        }
    }

    private IAudioEndpointVolume GetDefaultVolume()
    {
        var enumerator = GetEnumerator();
        BindVolume(enumerator, GetDefaultId(enumerator, EDataFlow.eRender));
        return _currentVolume ?? throw new InvalidOperationException("There is no default render endpoint.");
    }

    private static string? GetDefaultId(IMMDeviceEnumerator enumerator, EDataFlow flow)
    {
        int hr = enumerator.GetDefaultAudioEndpoint(flow, ERole.eMultimedia, out var device);
        if (hr == NoDefaultEndpoint) return null;
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            Marshal.ThrowExceptionForHR(device.GetId(out var id));
            return id;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    private static List<AudioDeviceInfo> EnumDevices(IMMDeviceEnumerator enumerator, EDataFlow flow, string? defaultId)
    {
        Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(flow, DeviceState.Active, out var collection));
        try
        {
            Marshal.ThrowExceptionForHR(collection.GetCount(out var count));
            var devices = new List<AudioDeviceInfo>(checked((int)count));
            for (uint index = 0; index < count; index++)
            {
                Marshal.ThrowExceptionForHR(collection.Item(index, out var device));
                try
                {
                    Marshal.ThrowExceptionForHR(device.GetId(out var id));
                    devices.Add(new AudioDeviceInfo(id, TryGetFriendlyName(device) ?? id,
                        string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)));
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
            return devices;
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
        }
    }

    private static string? TryGetFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) < 0) return null;
        try
        {
            var key = PROPERTYKEY.PKEY_Device_FriendlyName;
            if (store.GetValue(ref key, out var value) < 0) return null;
            try
            {
                return value.vt == PROPVARIANT.VT_LPWSTR ? Marshal.PtrToStringUni(value.pwszVal) : null;
            }
            finally
            {
                Ole32.PropVariantClear(ref value);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private void BindVolume(IMMDeviceEnumerator enumerator, string? defaultId)
    {
        if (string.Equals(_monitoredDefaultOutputId, defaultId, StringComparison.OrdinalIgnoreCase)) return;
        UnbindVolume();
        if (defaultId is null) return;

        Marshal.ThrowExceptionForHR(enumerator.GetDevice(defaultId, out var device));
        try
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var instance));
            try
            {
                var volume = (IAudioEndpointVolume)instance;
                var callback = new VolumeCallback(this);
                Marshal.ThrowExceptionForHR(volume.RegisterControlChangeNotify(callback));
                _currentVolume = volume;
                _volumeCallback = callback;
                _monitoredDefaultOutputId = defaultId;
            }
            catch
            {
                Marshal.ReleaseComObject(instance);
                throw;
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    private void UnbindVolume()
    {
        if (_currentVolume is { } volume)
        {
            volume.UnregisterControlChangeNotify(_volumeCallback!);
            Marshal.ReleaseComObject(volume);
            _currentVolume = null;
            _volumeCallback = null;
        }
        _monitoredDefaultOutputId = null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_isDisposed) return;
            _isDisposed = true;
            UnbindVolume();
            if (_enumerator is { } enumerator)
            {
                enumerator.UnregisterEndpointNotificationCallback(_notificationClient!);
                Marshal.ReleaseComObject(enumerator);
                _enumerator = null;
                _notificationClient = null;
            }
        }
    }

    // Core Audio requires callbacks to return without taking locks, calling COM, or releasing an endpoint.
    private int QueueStateChanged()
    {
        if (Interlocked.Exchange(ref _notificationQueued, 1) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static (WindowsCoreAudioBackend backend) =>
            {
                Interlocked.Exchange(ref backend._notificationQueued, 0);
                EventHandler? handler;
                lock (backend._lock)
                {
                    if (backend._isDisposed) return;
                    handler = backend.StateChanged;
                }
                handler?.Invoke(backend, EventArgs.Empty);
            }, this, preferLocal: false);
        }
        return 0; // S_OK
    }

    private sealed class NotificationClient(WindowsCoreAudioBackend owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string pwstrDeviceId, DeviceState dwNewState) => owner.QueueStateChanged();
        public int OnDeviceAdded(string pwstrDeviceId) => owner.QueueStateChanged();
        public int OnDeviceRemoved(string pwstrDeviceId) => owner.QueueStateChanged();
        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? pwstrDefaultDeviceId) =>
            role == ERole.eMultimedia ? owner.QueueStateChanged() : 0;
        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) =>
            key.fmtid == PROPERTYKEY.PKEY_Device_FriendlyName.fmtid && key.pid == PROPERTYKEY.PKEY_Device_FriendlyName.pid
                ? owner.QueueStateChanged() : 0;
    }

    private sealed class VolumeCallback(WindowsCoreAudioBackend owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr pNotifyData) => owner.QueueStateChanged();
    }
}
