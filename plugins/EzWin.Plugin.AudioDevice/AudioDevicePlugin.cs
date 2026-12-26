using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.AudioDevice;

public class AudioDevicePluginState
{
    [JsonPropertyName("volume")]
    public int Volume { get; set; }

    [JsonPropertyName("isMuted")]
    public bool IsMuted { get; set; }

    [JsonPropertyName("outputDevices")]
    public List<AudioDeviceDto> OutputDevices { get; set; } = new();

    [JsonPropertyName("defaultOutputId")]
    public string? DefaultOutputId { get; set; }

    [JsonPropertyName("inputDevices")]
    public List<AudioDeviceDto> InputDevices { get; set; } = new();

    [JsonPropertyName("defaultInputId")]
    public string? DefaultInputId { get; set; }

    [JsonPropertyName("hasDefaultOutput")]
    public bool HasDefaultOutput => DefaultOutputId is not (null or "none");

    [JsonPropertyName("hasOutputDevices")]
    public bool HasOutputDevices => OutputDevices.Count > 0 && OutputDevices[0].Id != "none";

    [JsonPropertyName("hasInputDevices")]
    public bool HasInputDevices => InputDevices.Count > 0 && InputDevices[0].Id != "none";
}

public class AudioDeviceDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }
}

public class AudioDevicePlugin : IPlugin
{
    private static readonly AudioRole[] DefaultRoles = [AudioRole.Console, AudioRole.Multimedia];
    private static readonly AudioRole[] AllRoles = [AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications];
    private readonly IAudioDeviceBackend? _injectedBackend;
    private readonly object _lock = new();
    private IAudioDeviceBackend? _backend;
    private IPluginHostContext? _hostContext;
    private AudioSystemState? _lastState;

    public AudioDevicePlugin()
    {
    }

    private static IAudioDeviceBackend CreateDefaultBackend()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCoreAudioBackend();
        }
        return new FallbackAudioDeviceBackend();
    }

    public AudioDevicePlugin(IAudioDeviceBackend backend)
    {
        _injectedBackend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "set_volume",
                    Title = "调节主音量",
                    Description = "设置系统主输出音量（0–100）",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "volume": { "type": "integer", "minimum": 0, "maximum": 100 }
                        },
                        "required": ["volume"]
                    }
                    """
                },
                new()
                {
                    Id = "set_mute",
                    Title = "静音切换",
                    Description = "设置系统主输出静音状态",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "isMuted": { "type": "boolean" }
                        },
                        "required": ["isMuted"]
                    }
                    """
                },
                new()
                {
                    Id = "set_default_output",
                    Title = "切换默认输出设备",
                    Description = "切换 Windows 默认音频播放设备",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "endpointId": { "type": "string" },
                            "roleScope": { "type": "string", "enum": ["default", "all"] }
                        },
                        "required": ["endpointId"]
                    }
                    """
                },
                new()
                {
                    Id = "set_default_input",
                    Title = "切换默认输入设备",
                    Description = "切换 Windows 默认音频录音设备",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "endpointId": { "type": "string" }
                        },
                        "required": ["endpointId"]
                    }
                    """
                },
                new()
                {
                    Id = "refresh",
                    Title = "刷新",
                    Description = "重新枚举系统音频设备并刷新当前音量状态"
                }
            },
            Ui = new UiDescriptor
            {
                Root = new ColumnNode
                {
                    Children = new List<UiNode>
                    {
                        new SliderNode
                        {
                            Field = "volume",
                            Label = "系统主音量",
                            Value = "$state.volume",
                            Min = 0,
                            Max = 100,
                            Step = 1,
                            Unit = "%",
                            EnabledWhen = "$state.hasDefaultOutput",
                            Command = "set_volume"
                        },
                        new SwitchNode
                        {
                            Field = "isMuted",
                            Label = "系统静音",
                            Value = "$state.isMuted",
                            EnabledWhen = "$state.hasDefaultOutput",
                            Command = "set_mute"
                        },
                        new SelectNode
                        {
                            Field = "endpointId",
                            Label = "输出设备",
                            Value = "$state.defaultOutputId",
                            OptionsBinding = "$state.outputDevices",
                            EnabledWhen = "$state.hasOutputDevices",
                            Command = "set_default_output"
                        },
                        new SelectNode
                        {
                            Field = "endpointId",
                            Label = "输入设备",
                            Value = "$state.defaultInputId",
                            OptionsBinding = "$state.inputDevices",
                            EnabledWhen = "$state.hasInputDevices",
                            Command = "set_default_input"
                        },
                        new ButtonNode { Label = "刷新音频设备", Command = "refresh", Variant = "secondary" }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_backend is not null) return Task.CompletedTask;
            _hostContext = hostContext;
            _backend = _injectedBackend ?? CreateDefaultBackend();
            _backend.StateChanged += OnBackendStateChanged;
            RefreshState(_backend);
        }

        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_backend is not { } backend)
                return Task.FromResult(CommandResult.Fail("音频插件未运行。", "AUDIO_UNAVAILABLE"));

            try
            {
                if (commandId == "refresh")
                {
                    PublishState(backend.GetCurrentState());
                    return Task.FromResult(CommandResult.Ok("音频设备状态已刷新。"));
                }
                if (commandId is not ("set_volume" or "set_mute" or "set_default_output" or "set_output_device" or "set_default_input"))
                    return Task.FromResult(CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND"));
                if (string.IsNullOrWhiteSpace(argsJson))
                    return Task.FromResult(CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS"));

                using var args = JsonDocument.Parse(argsJson);
                if (args.RootElement.ValueKind != JsonValueKind.Object)
                    return Task.FromResult(CommandResult.Fail("参数必须为 JSON 对象。", "INVALID_ARGUMENTS"));

                return Task.FromResult(commandId switch
                {
                    "set_volume" => SetVolume(backend, args.RootElement),
                    "set_mute" => SetMute(backend, args.RootElement),
                    _ => SetDefaultEndpoint(backend, args.RootElement, input: commandId == "set_default_input")
                });
            }
            catch (JsonException)
            {
                return Task.FromResult(CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS"));
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                _hostContext?.ReportFault("Windows 音频操作失败。", ex);
                RefreshState(backend);
                return Task.FromResult(CommandResult.Fail("Windows 未能完成音频操作。", "AUDIO_OPERATION_FAILED"));
            }
        }
    }

    private CommandResult SetVolume(IAudioDeviceBackend backend, JsonElement args)
    {
        if (!args.TryGetProperty("volume", out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out int volume) || volume is < 0 or > 100)
            return CommandResult.Fail("音量值必须为 0 到 100 之间的整数。", "INVALID_ARGUMENTS");

        backend.SetVolume(volume);
        var snapshot = backend.GetCurrentState();
        PublishState(snapshot);
        return CommandResult.Ok(new { volume = snapshot.Volume });
    }

    private CommandResult SetMute(IAudioDeviceBackend backend, JsonElement args)
    {
        if (!args.TryGetProperty("isMuted", out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return CommandResult.Fail("isMuted 必须为布尔值。", "INVALID_ARGUMENTS");

        backend.SetMute(value.GetBoolean());
        var snapshot = backend.GetCurrentState();
        PublishState(snapshot);
        return CommandResult.Ok(new { isMuted = snapshot.IsMuted });
    }

    private CommandResult SetDefaultEndpoint(IAudioDeviceBackend backend, JsonElement args, bool input)
    {
        if (!args.TryGetProperty("endpointId", out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            return CommandResult.Fail("endpointId 必须为非空字符串。", "INVALID_ARGUMENTS");

        var roleScope = "default";
        if (!input && args.TryGetProperty("roleScope", out var scope))
        {
            if (scope.ValueKind != JsonValueKind.String || scope.GetString() is not ("default" or "all"))
                return CommandResult.Fail("roleScope 必须为 default 或 all。", "INVALID_ARGUMENTS");
            roleScope = scope.GetString()!;
        }

        var endpointId = value.GetString()!;
        var snapshot = backend.GetCurrentState();
        var devices = input ? snapshot.InputDevices : snapshot.OutputDevices;
        var target = devices.FirstOrDefault(device => SameDevice(device.Id, endpointId));
        if (target is null)
            return CommandResult.Fail($"未找到可用的音频{(input ? "输入" : "输出")}设备。", "DEVICE_NOT_FOUND");

        backend.SetDefaultEndpoint(target.Id, roleScope == "all" ? AllRoles : DefaultRoles);
        snapshot = backend.GetCurrentState();
        PublishState(snapshot);
        if (!SameDevice(target.Id, input ? snapshot.DefaultInputId : snapshot.DefaultOutputId))
            return CommandResult.Fail("Windows 未确认切换默认音频设备。", "AUDIO_OPERATION_FAILED");

        return input
            ? CommandResult.Ok(new { endpointId = target.Id })
            : CommandResult.Ok(new { endpointId = target.Id, roleScope });
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_backend is { } backend)
            {
                _backend = null;
                backend.StateChanged -= OnBackendStateChanged;
                backend.Dispose();
            }
            _hostContext = null;
            _lastState = null;
        }
        return Task.CompletedTask;
    }

    private void OnBackendStateChanged(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            if (_backend is { } backend && ReferenceEquals(sender, backend))
                RefreshState(backend);
        }
    }

    private void RefreshState(IAudioDeviceBackend backend)
    {
        try
        {
            PublishState(backend.GetCurrentState());
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            _hostContext?.ReportFault("读取 Windows 音频状态失败。", ex);
        }
    }

    private static bool SameDevice(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private void PublishState(AudioSystemState snapshot)
    {
        if (_lastState is { } previous &&
            snapshot.Volume == previous.Volume &&
            snapshot.IsMuted == previous.IsMuted &&
            SameDevice(snapshot.DefaultOutputId, previous.DefaultOutputId) &&
            SameDevice(snapshot.DefaultInputId, previous.DefaultInputId) &&
            snapshot.OutputDevices.SequenceEqual(previous.OutputDevices) &&
            snapshot.InputDevices.SequenceEqual(previous.InputDevices))
            return;

        _hostContext!.PublishState(new AudioDevicePluginState
        {
            Volume = snapshot.Volume,
            IsMuted = snapshot.IsMuted,
            DefaultOutputId = snapshot.OutputDevices.Count == 0 ? "none" : snapshot.DefaultOutputId,
            DefaultInputId = snapshot.InputDevices.Count == 0 ? "none" : snapshot.DefaultInputId,
            OutputDevices = ToOptions(snapshot.OutputDevices, "未检测到可用音频输出设备"),
            InputDevices = ToOptions(snapshot.InputDevices, "未检测到可用音频输入设备")
        });
        _lastState = snapshot;
    }

    private static List<AudioDeviceDto> ToOptions(IReadOnlyList<AudioDeviceInfo> devices, string emptyLabel) =>
        devices.Count == 0
            ? [new AudioDeviceDto { Id = "none", Name = emptyLabel, IsDefault = true }]
            : devices.Select(device => new AudioDeviceDto { Id = device.Id, Name = device.Name, IsDefault = device.IsDefault }).ToList();
}
