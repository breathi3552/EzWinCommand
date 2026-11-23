using EzWin.Plugin.AudioDevice.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeAudioDeviceBackend : IAudioDeviceBackend
{
    public event EventHandler? StateChanged;

    public int Volume { get; set; } = 50;
    public bool IsMuted { get; set; } = false;
    public List<AudioDeviceInfo> OutputDevices { get; set; } = new();
    public string? DefaultOutputId { get; set; }
    public List<AudioDeviceInfo> InputDevices { get; set; } = new();
    public string? DefaultInputId { get; set; }

    public List<(string EndpointId, AudioRole[] Roles)> SetDefaultEndpointCalls { get; } = new();
    public List<int> SetVolumeCalls { get; } = new();
    public List<bool> SetMuteCalls { get; } = new();
    public bool IsDisposed { get; private set; }

    public AudioSystemState GetCurrentState()
    {
        return new AudioSystemState(
            Volume,
            IsMuted,
            OutputDevices.ToList(),
            DefaultOutputId,
            InputDevices.ToList(),
            DefaultInputId
        );
    }

    public void SetVolume(int volume)
    {
        SetVolumeCalls.Add(volume);
        Volume = volume;
    }

    public void SetMute(bool isMuted)
    {
        SetMuteCalls.Add(isMuted);
        IsMuted = isMuted;
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        SetDefaultEndpointCalls.Add((endpointId, roles));
        if (OutputDevices.Any(d => d.Id == endpointId))
        {
            DefaultOutputId = endpointId;
            OutputDevices = OutputDevices.Select(d => d with { IsDefault = (d.Id == endpointId) }).ToList();
        }
        else if (InputDevices.Any(d => d.Id == endpointId))
        {
            DefaultInputId = endpointId;
            InputDevices = InputDevices.Select(d => d with { IsDefault = (d.Id == endpointId) }).ToList();
        }
    }

    public void TriggerStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}
