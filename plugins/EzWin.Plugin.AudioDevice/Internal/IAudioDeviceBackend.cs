namespace EzWin.Plugin.AudioDevice.Internal;

public enum AudioDataFlow
{
    Render = 0,
    Capture = 1,
    All = 2
}

public enum AudioRole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2
}

public record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public record AudioSystemState(
    int Volume,
    bool IsMuted,
    IReadOnlyList<AudioDeviceInfo> OutputDevices,
    string? DefaultOutputId,
    IReadOnlyList<AudioDeviceInfo> InputDevices,
    string? DefaultInputId
);

public interface IAudioDeviceBackend : IDisposable
{
    event EventHandler? StateChanged;

    AudioSystemState GetCurrentState();
    void SetVolume(int volume);
    void SetMute(bool isMuted);
    void SetDefaultEndpoint(string endpointId, AudioRole[] roles);
}
