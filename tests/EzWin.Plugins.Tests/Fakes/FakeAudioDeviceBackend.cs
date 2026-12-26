using EzWin.Plugin.AudioDevice.Internal;

namespace EzWin.Plugins.Tests.Fakes;

internal sealed class FakeAudioDeviceBackend(List<WindowsRequest>? requests = null) : IAudioDeviceBackend
{
    public event EventHandler? StateChanged;
    public int Volume { get; set; } = 50;
    public int? ConfirmedVolume { get; set; }
    public bool IsMuted { get; set; }
    public List<AudioDeviceInfo> OutputDevices { get; init; } = [];
    public List<AudioDeviceInfo> InputDevices { get; init; } = [];
    public string? DefaultOutputId { get; set; }
    public string? DefaultInputId { get; set; }
    public bool AcceptDefaultEndpointChanges { get; set; } = true;
    public bool IsDisposed { get; private set; }
    public List<WindowsRequest> Requests { get; } = requests ?? [];

    public AudioSystemState GetCurrentState() =>
        new(Volume, IsMuted, OutputDevices.ToArray(), DefaultOutputId, InputDevices.ToArray(), DefaultInputId);

    public void SetVolume(int volume)
    {
        Requests.Add(new VolumeRequest(volume));
        Volume = ConfirmedVolume ?? volume;
    }

    public void SetMute(bool isMuted)
    {
        Requests.Add(new MuteRequest(isMuted));
        IsMuted = isMuted;
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        Requests.Add(new AudioEndpointRequest(endpointId, roles));
        if (!AcceptDefaultEndpointChanges) return;
        if (SelectEndpoint(OutputDevices, endpointId)) DefaultOutputId = endpointId;
        else if (SelectEndpoint(InputDevices, endpointId)) DefaultInputId = endpointId;
    }

    public void NotifyChange() => StateChanged?.Invoke(this, EventArgs.Empty);
    public void Dispose() => IsDisposed = true;

    private static bool SelectEndpoint(List<AudioDeviceInfo> devices, string endpointId)
    {
        if (!devices.Exists(device => device.Id == endpointId)) return false;
        for (int i = 0; i < devices.Count; i++)
            devices[i] = devices[i] with { IsDefault = devices[i].Id == endpointId };
        return true;
    }
}
