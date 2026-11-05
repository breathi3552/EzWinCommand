namespace EzWin.Plugin.AudioDevice.Internal;

public class FallbackAudioDeviceBackend : IAudioDeviceBackend
{
    private int _volume = 50;
    private bool _isMuted = false;
    private readonly List<AudioDeviceInfo> _outputDevices = new()
    {
        new("default-output", "系统默认音频输出 (模拟)", true)
    };
    private string? _defaultOutputId = "default-output";
    private readonly List<AudioDeviceInfo> _inputDevices = new()
    {
        new("default-input", "系统默认音频输入 (模拟)", true)
    };
    private string? _defaultInputId = "default-input";

    public event EventHandler? StateChanged;

    public AudioSystemState GetCurrentState()
    {
        return new AudioSystemState(
            Volume: _volume,
            IsMuted: _isMuted,
            OutputDevices: _outputDevices,
            DefaultOutputId: _defaultOutputId,
            InputDevices: _inputDevices,
            DefaultInputId: _defaultInputId
        );
    }

    public void SetVolume(int volume)
    {
        _volume = Math.Clamp(volume, 0, 100);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetMute(bool isMuted)
    {
        _isMuted = isMuted;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole[] roles)
    {
        var outDev = _outputDevices.FirstOrDefault(d => d.Id == endpointId);
        if (outDev != null)
        {
            _defaultOutputId = endpointId;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var inDev = _inputDevices.FirstOrDefault(d => d.Id == endpointId);
        if (inDev != null)
        {
            _defaultInputId = endpointId;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
    }
}
