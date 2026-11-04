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
    private IPluginHostContext? _hostContext;
    private bool _isStopped;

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
        _hostContext = hostContext;
        _isStopped = false;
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
            "set_default_output" => Task.FromResult(HandleSetDefaultOutput(argsJson)),
            "set_default_input" => Task.FromResult(HandleSetDefaultInput(argsJson)),
            _ => Task.FromResult(CommandResult.Fail($"Unknown command: {commandId}", "COMMAND_NOT_FOUND"))
        };
    }

    private CommandResult HandleSetDefaultOutput(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("endpointId", out var endpointElem) ||
                endpointElem.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return CommandResult.Fail("endpointId is required.", "INVALID_ARGUMENTS");
            }

            var endpointId = endpointElem.GetString();
            if (string.IsNullOrWhiteSpace(endpointId))
            {
                return CommandResult.Fail("endpointId cannot be empty.", "INVALID_ARGUMENTS");
            }

            var currentState = _backend.GetCurrentState();
            var targetDevice = currentState.OutputDevices.FirstOrDefault(d =>
                string.Equals(d.Id, endpointId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Name, endpointId, StringComparison.OrdinalIgnoreCase));
            if (targetDevice == null)
            {
                return CommandResult.Fail($"Output device '{endpointId}' was not found.", "DEVICE_NOT_FOUND");
            }

            var roleScope = "default";
            if (doc.RootElement.TryGetProperty("roleScope", out var roleScopeElem) &&
                roleScopeElem.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                roleScope = roleScopeElem.GetString() ?? "default";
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
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
        }
    }

    private CommandResult HandleSetDefaultInput(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("endpointId", out var endpointElem) ||
                endpointElem.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return CommandResult.Fail("endpointId is required.", "INVALID_ARGUMENTS");
            }

            var endpointId = endpointElem.GetString();
            if (string.IsNullOrWhiteSpace(endpointId))
            {
                return CommandResult.Fail("endpointId cannot be empty.", "INVALID_ARGUMENTS");
            }

            var currentState = _backend.GetCurrentState();
            var targetDevice = currentState.InputDevices.FirstOrDefault(d =>
                string.Equals(d.Id, endpointId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Name, endpointId, StringComparison.OrdinalIgnoreCase));
            if (targetDevice == null)
            {
                return CommandResult.Fail($"Input device '{endpointId}' was not found.", "DEVICE_NOT_FOUND");
            }

            AudioRole[] roles = new[] { AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications };

            _backend.SetDefaultEndpoint(targetDevice.Id, roles);
            PublishCurrentState();

            return CommandResult.Ok(new { endpointId = targetDevice.Id });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
        }
    }

    private CommandResult HandleSetVolume(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("volume", out var volElement) ||
                volElement.ValueKind != System.Text.Json.JsonValueKind.Number ||
                !volElement.TryGetInt32(out var vol) ||
                vol < 0 || vol > 100)
            {
                return CommandResult.Fail("Volume must be an integer between 0 and 100.", "INVALID_ARGUMENTS");
            }

            _backend.SetVolume(vol);
            PublishCurrentState();
            return CommandResult.Ok(new { volume = vol });
        }
        catch (System.Text.Json.JsonException)
        {
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _isStopped = true;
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
        if (_hostContext == null || _isStopped) return;

        var sysState = _backend.GetCurrentState();
        var stateDto = new AudioDevicePluginState
        {
            Volume = sysState.Volume,
            IsMuted = sysState.IsMuted,
            DefaultOutputId = sysState.DefaultOutputId,
            DefaultInputId = sysState.DefaultInputId,
            OutputDevices = sysState.OutputDevices.Select(d => new AudioDeviceDto
            {
                Id = d.Id,
                Name = d.Name,
                IsDefault = d.IsDefault
            }).ToList(),
            InputDevices = sysState.InputDevices.Select(d => new AudioDeviceDto
            {
                Id = d.Id,
                Name = d.Name,
                IsDefault = d.IsDefault
            }).ToList()
        };

        _hostContext.PublishState(stateDto);
    }
}
