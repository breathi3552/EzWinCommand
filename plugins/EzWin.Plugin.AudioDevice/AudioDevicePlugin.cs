using System.Runtime.InteropServices;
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
    private readonly IAudioDeviceBackend _backend;
    private readonly object _lock = new();
    private IPluginHostContext? _hostContext;
    private bool _isStopped;
    private string? _lastPublishedStateJson;
    public AudioDevicePlugin() : this(CreateDefaultBackend())
    {
    }

    private static IAudioDeviceBackend CreateDefaultBackend()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WindowsCoreAudioBackend();
        }
        return new FallbackAudioDeviceBackend();
    }

    public AudioDevicePlugin(IAudioDeviceBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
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
                            Command = "set_volume"
                        },
                        new SwitchNode
                        {
                            Field = "isMuted",
                            Label = "系统静音",
                            Value = "$state.isMuted",
                            Command = "set_mute"
                        },
                        new SelectNode
                        {
                            Field = "endpointId",
                            Label = "输出设备",
                            Value = "$state.defaultOutputId",
                            OptionsBinding = "$state.outputDevices",
                            Command = "set_default_output"
                        },
                        new SelectNode
                        {
                            Field = "endpointId",
                            Label = "输入设备",
                            Value = "$state.defaultInputId",
                            OptionsBinding = "$state.inputDevices",
                            Command = "set_default_input"
                        }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _hostContext = hostContext;
            _isStopped = false;
            _lastPublishedStateJson = null;
        }
        _backend.StateChanged += OnBackendStateChanged;

        PublishCurrentState();

        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        return commandId switch
        {
            "set_volume" => Task.FromResult(HandleSetVolume(argsJson)),
            "set_mute" => Task.FromResult(HandleSetMute(argsJson)),
            "set_default_output" => Task.FromResult(HandleSetDefaultOutput(argsJson)),
            "set_output_device" => Task.FromResult(HandleSetDefaultOutput(argsJson)),
            "set_default_input" => Task.FromResult(HandleSetDefaultInput(argsJson)),
            "refresh" => Task.FromResult(HandleRefresh()),
            _ => Task.FromResult(CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND"))
        };
    }

    private CommandResult HandleRefresh()
    {
        PublishCurrentState();
        return CommandResult.Ok("音频设备状态已刷新。");
    }

    private CommandResult HandleSetMute(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("isMuted", out var muteElement) ||
                (muteElement.ValueKind != System.Text.Json.JsonValueKind.True &&
                 muteElement.ValueKind != System.Text.Json.JsonValueKind.False))
            {
                return CommandResult.Fail("isMuted 必须为布尔值。", "INVALID_ARGUMENTS");
            }

            var isMuted = muteElement.GetBoolean();
            _backend.SetMute(isMuted);
            PublishCurrentState();
            return CommandResult.Ok(new { isMuted });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }
    }

    private CommandResult HandleSetDefaultOutput(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("endpointId", out var endpointElem) ||
                endpointElem.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return CommandResult.Fail("缺少 endpointId 参数。", "INVALID_ARGUMENTS");
            }

            var endpointId = endpointElem.GetString();
            if (string.IsNullOrWhiteSpace(endpointId))
            {
                return CommandResult.Fail("endpointId 不能为空。", "INVALID_ARGUMENTS");
            }

            var roleScope = "default";
            if (doc.RootElement.TryGetProperty("roleScope", out var roleScopeElem) &&
                roleScopeElem.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                roleScope = roleScopeElem.GetString() ?? "default";
            }

            var currentState = _backend.GetCurrentState();
            var targetDevice = currentState.OutputDevices.FirstOrDefault(d =>
                string.Equals(d.Id, endpointId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Name, endpointId, StringComparison.OrdinalIgnoreCase));
            if (targetDevice == null)
            {
                if (string.Equals(endpointId, "none", StringComparison.OrdinalIgnoreCase) && currentState.OutputDevices.Count == 0)
                {
                    PublishCurrentState();
                    return CommandResult.Ok(new { endpointId = "none", roleScope });
                }
                return CommandResult.Fail($"未找到音频输出设备 '{endpointId}'。", "DEVICE_NOT_FOUND");
            }

            AudioRole[] roles = roleScope.Equals("all", StringComparison.OrdinalIgnoreCase)
                ? new[] { AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications }
                : new[] { AudioRole.Console, AudioRole.Multimedia };

            _backend.SetDefaultEndpoint(targetDevice.Id, roles);
            PublishCurrentState();

            return CommandResult.Ok(new { endpointId = targetDevice.Id, roleScope });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }
    }

    private CommandResult HandleSetDefaultInput(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("endpointId", out var endpointElem) ||
                endpointElem.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return CommandResult.Fail("缺少 endpointId 参数。", "INVALID_ARGUMENTS");
            }

            var endpointId = endpointElem.GetString();
            if (string.IsNullOrWhiteSpace(endpointId))
            {
                return CommandResult.Fail("endpointId 不能为空。", "INVALID_ARGUMENTS");
            }

            var currentState = _backend.GetCurrentState();
            var targetDevice = currentState.InputDevices.FirstOrDefault(d =>
                string.Equals(d.Id, endpointId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Name, endpointId, StringComparison.OrdinalIgnoreCase));
            if (targetDevice == null)
            {
                if (string.Equals(endpointId, "none", StringComparison.OrdinalIgnoreCase) && currentState.InputDevices.Count == 0)
                {
                    PublishCurrentState();
                    return CommandResult.Ok(new { endpointId = "none" });
                }
                return CommandResult.Fail($"未找到音频输入设备 '{endpointId}'。", "DEVICE_NOT_FOUND");
            }

            AudioRole[] roles = new[] { AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications };

            _backend.SetDefaultEndpoint(targetDevice.Id, roles);
            PublishCurrentState();

            return CommandResult.Ok(new { endpointId = targetDevice.Id });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }
    }

    private CommandResult HandleSetVolume(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("volume", out var volElement) ||
                volElement.ValueKind != System.Text.Json.JsonValueKind.Number ||
                !volElement.TryGetInt32(out var vol) ||
                vol < 0 || vol > 100)
            {
                return CommandResult.Fail("音量值必须为 0 到 100 之间的整数。", "INVALID_ARGUMENTS");
            }

            _backend.SetVolume(vol);
            PublishCurrentState();
            return CommandResult.Ok(new { volume = vol });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _isStopped = true;
            _lastPublishedStateJson = null;
        }
        _backend.StateChanged -= OnBackendStateChanged;
        _backend.Dispose();
        return Task.CompletedTask;
    }

    private void OnBackendStateChanged(object? sender, EventArgs e)
    {
        if (_isStopped) return;
        PublishCurrentState();
    }

    private void PublishCurrentState()
    {
        lock (_lock)
        {
            if (_hostContext == null || _isStopped) return;
            var sysState = _backend.GetCurrentState();
            var outputs = sysState.OutputDevices.Select(d => new AudioDeviceDto
            {
                Id = d.Id,
                Name = d.Name,
                IsDefault = d.IsDefault
            }).ToList();

            var inputs = sysState.InputDevices.Select(d => new AudioDeviceDto
            {
                Id = d.Id,
                Name = d.Name,
                IsDefault = d.IsDefault
            }).ToList();

            var defaultOutId = sysState.DefaultOutputId;
            var defaultInId = sysState.DefaultInputId;

            if (outputs.Count == 0)
            {
                outputs.Add(new AudioDeviceDto
                {
                    Id = "none",
                    Name = "未检测到可用音频输出设备",
                    IsDefault = true
                });
                defaultOutId = "none";
            }
            else if (string.IsNullOrEmpty(defaultOutId))
            {
                defaultOutId = outputs.FirstOrDefault(d => d.IsDefault)?.Id ?? outputs[0].Id;
            }

            if (inputs.Count == 0)
            {
                inputs.Add(new AudioDeviceDto
                {
                    Id = "none",
                    Name = "未检测到可用音频输入设备",
                    IsDefault = true
                });
                defaultInId = "none";
            }
            else if (string.IsNullOrEmpty(defaultInId))
            {
                defaultInId = inputs.FirstOrDefault(d => d.IsDefault)?.Id ?? inputs[0].Id;
            }

            var stateDto = new AudioDevicePluginState
            {
                Volume = sysState.Volume,
                IsMuted = sysState.IsMuted,
                DefaultOutputId = defaultOutId,
                DefaultInputId = defaultInId,
                OutputDevices = outputs,
                InputDevices = inputs
            };
            var stateJson = System.Text.Json.JsonSerializer.Serialize(stateDto);
            if (string.Equals(_lastPublishedStateJson, stateJson, StringComparison.Ordinal))
            {
                return;
            }

            _lastPublishedStateJson = stateJson;
            _hostContext.PublishState(stateDto);
        }
    }
}
