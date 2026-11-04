namespace EzWin.Plugin.AudioDevice.Internal;

public class FallbackAudioDeviceBackend : IAudioDeviceBackend
{
    public event EventHandler? StateChanged
    {
        add { }
        remove { }
    }

    public AudioSystemState GetCurrentState()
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

    public void SetVolume(int volume)
    {
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
    }

    public void Dispose()
    {
    }
}
