namespace EzWin.Plugin.AudioDevice.Internal;

public class FallbackAudioDeviceBackend : IAudioDeviceBackend
{
    public event EventHandler? StateChanged { add { } remove { } }

    public AudioSystemState GetCurrentState() =>
        new(0, false, Array.Empty<AudioDeviceInfo>(), null, Array.Empty<AudioDeviceInfo>(), null);

    public void SetVolume(int volume) => throw Unavailable();
    public void SetMute(bool isMuted) => throw Unavailable();
    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles) => throw Unavailable();

    private static InvalidOperationException Unavailable() => new("Windows Core Audio is unavailable.");

    public void Dispose()
    {
    }
}
