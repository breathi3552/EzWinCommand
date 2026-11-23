using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EzWin.Plugin.AudioDevice.Internal.CoreAudio;

namespace EzWin.Plugin.AudioDevice.Internal;

[SupportedOSPlatform("windows")]
public class WindowsCoreAudioBackend : IAudioDeviceBackend
{
    private readonly object _lock = new();
    private IMMDeviceEnumerator? _enumerator;
    private NotificationClient? _notificationClient;
    private IAudioEndpointVolume? _currentVolume;
    private VolumeCallback? _volumeCallback;
    private string? _monitoredDefaultOutputId;
    private bool _isDisposed;

    public event EventHandler? StateChanged;

    public WindowsCoreAudioBackend()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _notificationClient = new NotificationClient(this);
            _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
            BindCurrentDefaultVolume_NoLock();
        }
        catch
        {
            // Fallback gracefully on headless or unsupported systems
            _enumerator = null;
            _notificationClient = null;
        }
    }

    public AudioSystemState GetCurrentState()
    {
        lock (_lock)
        {
            if (_enumerator == null || _isDisposed)
            {
                return new AudioSystemState(
                    Volume: 0,
                    IsMuted: false,
                    OutputDevices: Array.Empty<AudioDeviceInfo>(),
                    DefaultOutputId: null,
                    InputDevices: Array.Empty<AudioDeviceInfo>(),
                    DefaultInputId: null
                );
            }

            try
            {
                var defaultOutId = TryGetDefaultDeviceId(EDataFlow.eRender, ERole.eMultimedia);
                var defaultInId = TryGetDefaultDeviceId(EDataFlow.eCapture, ERole.eMultimedia);

                var outputs = EnumDevices(EDataFlow.eRender, defaultOutId);
                var inputs = EnumDevices(EDataFlow.eCapture, defaultInId);

                var (volume, isMuted) = ReadCurrentVolume_NoLock(defaultOutId);

                return new AudioSystemState(
                    Volume: volume,
                    IsMuted: isMuted,
                    OutputDevices: outputs,
                    DefaultOutputId: defaultOutId,
                    InputDevices: inputs,
                    DefaultInputId: defaultInId
                );
            }
            catch
            {
                return new AudioSystemState(
                    Volume: 0,
                    IsMuted: false,
                    OutputDevices: Array.Empty<AudioDeviceInfo>(),
                    DefaultOutputId: null,
                    InputDevices: Array.Empty<AudioDeviceInfo>(),
                    DefaultInputId: null
                );
            }
        }
    }

    public void SetVolume(int volume)
    {
        lock (_lock)
        {
            if (_enumerator == null || _isDisposed) return;

            try
            {
                var defaultOutId = TryGetDefaultDeviceId(EDataFlow.eRender, ERole.eMultimedia);
                EnsureVolumeBound_NoLock(defaultOutId);

                if (_currentVolume != null)
                {
                    float scalar = Math.Clamp(volume / 100.0f, 0.0f, 1.0f);
                    var guid = Guid.Empty;
                    _currentVolume.SetMasterVolumeLevelScalar(scalar, ref guid);
                }
            }
            catch
            {
                // Degrade safely
            }
        }
    }

    public void SetMute(bool isMuted)
    {
        lock (_lock)
        {
            if (_enumerator == null || _isDisposed) return;

            try
            {
                var defaultOutId = TryGetDefaultDeviceId(EDataFlow.eRender, ERole.eMultimedia);
                EnsureVolumeBound_NoLock(defaultOutId);

                if (_currentVolume != null)
                {
                    var guid = Guid.Empty;
                    _currentVolume.SetMute(isMuted, ref guid);
                }
            }
            catch
            {
                // Degrade safely
            }
        }
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        try
        {
            foreach (var role in roles)
            {
                var eRole = role switch
                {
                    AudioRole.Console => ERole.eConsole,
                    AudioRole.Multimedia => ERole.eMultimedia,
                    AudioRole.Communications => ERole.eCommunications,
                    _ => ERole.eConsole
                };

                PolicyConfigHelper.SetDefaultEndpoint(endpointId, eRole);
            }
        }
        catch
        {
            // Degrade safely
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_isDisposed) return;
            _isDisposed = true;

            UnbindCurrentVolume_NoLock();

            if (_enumerator != null && _notificationClient != null)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                }
                catch { }
            }

            if (_enumerator != null && Marshal.IsComObject(_enumerator))
            {
                try { Marshal.ReleaseComObject(_enumerator); } catch { }
                _enumerator = null;
            }
        }
    }

    private string? TryGetDefaultDeviceId(EDataFlow flow, ERole role)
    {
        if (_enumerator == null) return null;

        var hr = _enumerator.GetDefaultAudioEndpoint(flow, role, out var device);
        if (hr < 0 || device == null) return null;

        try
        {
            device.GetId(out var id);
            return id;
        }
        finally
        {
            if (Marshal.IsComObject(device))
            {
                Marshal.ReleaseComObject(device);
            }
        }
    }

    private List<AudioDeviceInfo> EnumDevices(EDataFlow flow, string? defaultId)
    {
        var list = new List<AudioDeviceInfo>();
        if (_enumerator == null) return list;

        var hr = _enumerator.EnumAudioEndpoints(flow, DeviceState.Active, out var collection);
        if (hr < 0 || collection == null) return list;

        try
        {
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) >= 0 && device != null)
                {
                    try
                    {
                        device.GetId(out var id);
                        var friendlyName = GetDeviceFriendlyName(device) ?? $"Audio Device {i + 1}";
                        bool isDefault = !string.IsNullOrEmpty(defaultId) && string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        list.Add(new AudioDeviceInfo(id, friendlyName, isDefault));
                    }
                    finally
                    {
                        if (Marshal.IsComObject(device))
                        {
                            Marshal.ReleaseComObject(device);
                        }
                    }
                }
            }
        }
        finally
        {
            if (Marshal.IsComObject(collection))
            {
                Marshal.ReleaseComObject(collection);
            }
        }

        return list;
    }

    private static string? GetDeviceFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) >= 0 && store != null)
        {
            try
            {
                var key = PROPERTYKEY.PKEY_Device_FriendlyName;
                if (store.GetValue(ref key, out var pv) >= 0)
                {
                    try
                    {
                        if (pv.vt == PROPVARIANT.VT_LPWSTR && pv.pwszVal != IntPtr.Zero)
                        {
                            return Marshal.PtrToStringUni(pv.pwszVal);
                        }
                    }
                    finally
                    {
                        Ole32.PropVariantClear(ref pv);
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(store))
                {
                    Marshal.ReleaseComObject(store);
                }
            }
        }

        return null;
    }

    private (int Volume, bool IsMuted) ReadCurrentVolume_NoLock(string? defaultOutId)
    {
        EnsureVolumeBound_NoLock(defaultOutId);

        if (_currentVolume == null)
        {
            return (0, false);
        }

        try
        {
            _currentVolume.GetMasterVolumeLevelScalar(out var scalar);
            _currentVolume.GetMute(out var muted);
            int vol = Math.Clamp((int)Math.Round(scalar * 100f), 0, 100);
            return (vol, muted);
        }
        catch
        {
            return (0, false);
        }
    }

    private void EnsureVolumeBound_NoLock(string? defaultOutId)
    {
        if (_currentVolume != null && string.Equals(_monitoredDefaultOutputId, defaultOutId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        BindCurrentDefaultVolume_NoLock();
    }

    private void BindCurrentDefaultVolume_NoLock()
    {
        UnbindCurrentVolume_NoLock();

        if (_enumerator == null || _isDisposed) return;

        try
        {
            var hr = _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device);
            if (hr < 0 || device == null) return;

            try
            {
                device.GetId(out _monitoredDefaultOutputId);
                var iid = typeof(IAudioEndpointVolume).GUID;
                hr = device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var iface);
                if (hr >= 0 && iface is IAudioEndpointVolume vol)
                {
                    _currentVolume = vol;
                    _volumeCallback = new VolumeCallback(this);
                    _currentVolume.RegisterControlChangeNotify(_volumeCallback);
                }
            }
            finally
            {
                if (Marshal.IsComObject(device))
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        catch
        {
            UnbindCurrentVolume_NoLock();
        }
    }

    private void UnbindCurrentVolume_NoLock()
    {
        if (_currentVolume != null)
        {
            if (_volumeCallback != null)
            {
                try { _currentVolume.UnregisterControlChangeNotify(_volumeCallback); } catch { }
                _volumeCallback = null;
            }

            if (Marshal.IsComObject(_currentVolume))
            {
                try { Marshal.ReleaseComObject(_currentVolume); } catch { }
            }
            _currentVolume = null;
        }
        _monitoredDefaultOutputId = null;
    }

    private void OnHardwareStateChanged()
    {
        lock (_lock)
        {
            if (_isDisposed) return;
            // Re-bind volume in case default device changed
            BindCurrentDefaultVolume_NoLock();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class NotificationClient : IMMNotificationClient
    {
        private readonly WindowsCoreAudioBackend _owner;

        public NotificationClient(WindowsCoreAudioBackend owner)
        {
            _owner = owner;
        }

        public void OnDeviceStateChanged(string pwstrDeviceId, DeviceState dwNewState) => _owner.OnHardwareStateChanged();
        public void OnDeviceAdded(string pwstrDeviceId) => _owner.OnHardwareStateChanged();
        public void OnDeviceRemoved(string pwstrDeviceId) => _owner.OnHardwareStateChanged();
        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string pwstrDefaultDeviceId) => _owner.OnHardwareStateChanged();
        public void OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => _owner.OnHardwareStateChanged();
    }

    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly WindowsCoreAudioBackend _owner;

        public VolumeCallback(WindowsCoreAudioBackend owner)
        {
            _owner = owner;
        }

        public int OnNotify(IntPtr pNotifyData)
        {
            _owner.StateChanged?.Invoke(_owner, EventArgs.Empty);
            return 0; // S_OK
        }
    }
}
