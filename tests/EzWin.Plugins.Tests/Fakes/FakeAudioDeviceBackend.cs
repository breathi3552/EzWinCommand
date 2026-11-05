using EzWin.Plugin.AudioDevice.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeAudioDeviceBackend : IAudioDeviceBackend
{
    public event EventHandler? StateChanged;

    public AudioSystemState CurrentState { get; set; } = new(
        Volume: 65,
        IsMuted: false,
        OutputDevices: new List<AudioDeviceInfo>
        {
            new("dev-out-1", "Speakers", true),
            new("dev-out-2", "Headphones", false)
        },
        DefaultOutputId: "dev-out-1",
        InputDevices: new List<AudioDeviceInfo>
        {
            new("dev-in-1", "Microphone", true)
        },
        DefaultInputId: "dev-in-1"
    );

    public int? LastSetVolume { get; private set; }
    public bool? LastSetMute { get; private set; }
    public (string EndpointId, AudioRole[] Roles)? LastSetDefaultEndpoint { get; private set; }
    public bool IsDisposed { get; private set; }

    public AudioSystemState GetCurrentState() => CurrentState;

    public void SetVolume(int volume)
    {
        LastSetVolume = volume;
        CurrentState = CurrentState with { Volume = volume };
    }

    public void SetMute(bool isMuted)
    {
        LastSetMute = isMuted;
        CurrentState = CurrentState with { IsMuted = isMuted };
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        LastSetDefaultEndpoint = (endpointId, roles);
        
        var isOutput = CurrentState.OutputDevices.Any(d => d.Id == endpointId);
        if (isOutput)
        {
            var updated = CurrentState.OutputDevices
                .Select(d => d with { IsDefault = d.Id == endpointId })
                .ToList();
            CurrentState = CurrentState with
            {
                OutputDevices = updated,
                DefaultOutputId = endpointId
            };
        }
        else
        {
            var updated = CurrentState.InputDevices
                .Select(d => d with { IsDefault = d.Id == endpointId })
                .ToList();
            CurrentState = CurrentState with
            {
                InputDevices = updated,
                DefaultInputId = endpointId
            };
        }
    }

    public void TriggerStateChanged(AudioSystemState newState)
    {
        CurrentState = newState;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}
