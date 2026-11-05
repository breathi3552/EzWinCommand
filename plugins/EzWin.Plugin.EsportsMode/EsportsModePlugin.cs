using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.EsportsMode;

public class EsportsModeConfig
{
    [JsonPropertyName("yyRoomId")]
    public string? YyRoomId { get; set; }

    [JsonPropertyName("steamPath")]
    public string? SteamPath { get; set; }

    [JsonPropertyName("steamEntryId")]
    public string SteamEntryId { get; set; } = "steam";

    [JsonPropertyName("gameAppId")]
    public string GameAppId { get; set; } = "730";

    [JsonPropertyName("gameLaunchArgs")]
    public string GameLaunchArgs { get; set; } = "-perfectworld";

    [JsonPropertyName("gameProcessName")]
    public string GameProcessName { get; set; } = "cs2";

    [JsonPropertyName("yyProcessName")]
    public string YyProcessName { get; set; } = "YY";

    [JsonPropertyName("enterAudioDevice")]
    public string? EnterAudioDevice { get; set; }

    [JsonPropertyName("exitAudioDevice")]
    public string? ExitAudioDevice { get; set; }
}

public class EsportsModePluginState
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "idle";

    [JsonPropertyName("lastAction")]
    public string? LastAction { get; set; }

    [JsonPropertyName("lastError")]
    public string? LastError { get; set; }

    [JsonPropertyName("failedStage")]
    public string? FailedStage { get; set; }

    [JsonPropertyName("yyRoomId")]
    public string? YyRoomId { get; set; }

    [JsonPropertyName("enterAudioDevice")]
    public string? EnterAudioDevice { get; set; }

    [JsonPropertyName("exitAudioDevice")]
    public string? ExitAudioDevice { get; set; }

    [JsonPropertyName("audioOutputDevices")]
    public List<SelectOption> AudioOutputDevices { get; set; } = new();
}

public class EsportsModePlugin : IPlugin
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private IPluginHostContext? _hostContext;
    private EsportsModeConfig _config = new();
    private readonly EsportsModePluginState _state = new();

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            ConfigSchema = """
            {
                "type": "object",
                "properties": {
                    "yyRoomId": { "type": ["string", "null"] },
                    "steamPath": { "type": ["string", "null"] },
                    "steamEntryId": { "type": "string" },
                    "gameAppId": { "type": "string" },
                    "gameLaunchArgs": { "type": "string" },
                    "gameProcessName": { "type": "string" },
                    "yyProcessName": { "type": "string" },
                    "enterAudioDevice": { "type": ["string", "null"] },
                    "exitAudioDevice": { "type": ["string", "null"] }
                }
            }
            """,
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "enter_esports",
                    Title = "进入电竞模式",
                    Description = "依次切换耳机、唤起 YY 进房、启动 Steam 与游戏",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {}
                    }
                    """
                },
                new()
                {
                    Id = "exit_esports",
                    Title = "退出电竞模式",
                    Description = "结束游戏与 YY 进程，恢复扬声器音频输出，保留 Steam",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {}
                    }
                    """
                },
                new()
                {
                    Id = "update_settings",
                    Title = "更新电竞配置",
                    Description = "热更新 YY 房间号、目标音频设备与应用路径",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "yyRoomId": { "type": ["string", "null"] },
                            "steamPath": { "type": ["string", "null"] },
                            "steamEntryId": { "type": "string" },
                            "enterAudioDevice": { "type": ["string", "null"] },
                            "exitAudioDevice": { "type": ["string", "null"] },
                            "gameAppId": { "type": "string" },
                            "gameLaunchArgs": { "type": "string" },
                            "gameProcessName": { "type": "string" }
                        }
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
                        new RowNode
                        {
                            Gap = "8px",
                            Align = "center",
                            Children = new List<UiNode>
                            {
                                new ButtonNode
                                {
                                    Label = "进入电竞模式",
                                    Variant = "primary",
                                    Command = "enter_esports"
                                },
                                new ButtonNode
                                {
                                    Label = "退出电竞模式",
                                    Variant = "secondary",
                                    Command = "exit_esports"
                                }
                            }
                        },
                        new TextNode
                        {
                            Value = "$state.status",
                            Variant = "caption"
                        },
                        new SectionNode
                        {
                            Title = "电竞配置",
                            Collapsible = true,
                            Collapsed = true,
                            Children = new List<UiNode>
                            {
                                new InputNode
                                {
                                    Field = "yyRoomId",
                                    Placeholder = "YY 房间号（纯数字）",
                                    DefaultValue = "$state.yyRoomId"
                                },
                                new SelectNode
                                {
                                    Field = "enterAudioDevice",
                                    Label = "进入音频设备",
                                    Value = "$state.enterAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices"
                                },
                                new SelectNode
                                {
                                    Field = "exitAudioDevice",
                                    Label = "退出音频设备",
                                    Value = "$state.exitAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices"
                                },
                                new ButtonNode
                                {
                                    Label = "保存设置",
                                    Command = "update_settings"
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _hostContext = hostContext;

        var configJson = hostContext.GetConfigJson();
        if (!string.IsNullOrWhiteSpace(configJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<EsportsModeConfig>(configJson);
                if (parsed != null) _config = parsed;
            }
            catch
            {
                // Ignore invalid initial config
            }
        }

        SyncStateFromConfig();
        PublishState();

        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(configJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<EsportsModeConfig>(configJson);
                if (parsed != null)
                {
                    _config = parsed;
                    SyncStateFromConfig();
                    PublishState();
                }
            }
            catch
            {
                // Ignore invalid config
            }
        }

        return Task.CompletedTask;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        return commandId switch
        {
            "enter_esports" => await HandleEnterEsportsAsync(cancellationToken),
            "exit_esports" => await HandleExitEsportsAsync(cancellationToken),
            "update_settings" => HandleUpdateSettings(argsJson),
            _ => CommandResult.Fail($"Unknown command: {commandId}", "COMMAND_NOT_FOUND")
        };
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private async Task<CommandResult> HandleEnterEsportsAsync(CancellationToken cancellationToken)
    {
        if (_hostContext == null)
        {
            return CommandResult.Fail("Plugin host context is not available.", "INVALID_HOST_STATE");
        }

        // 1. Validation Stage
        if (string.IsNullOrWhiteSpace(_config.YyRoomId) || !Regex.IsMatch(_config.YyRoomId, @"^\d+$"))
        {
            _state.Status = "error";
            _state.FailedStage = "validate_yy_room_id";
            _state.LastError = "YY room ID must be a non-empty numeric string.";
            PublishState();
            return CommandResult.Fail("YY room ID must be a non-empty numeric string.", "VALIDATION_ERROR", new { failedStage = "validate_yy_room_id" });
        }

        if (string.IsNullOrWhiteSpace(_config.SteamEntryId) || (_config.SteamPath != null && string.IsNullOrWhiteSpace(_config.SteamPath)))
        {
            _state.Status = "error";
            _state.FailedStage = "validate_steam_path";
            _state.LastError = "Steam entry ID or executable path must be configured.";
            PublishState();
            return CommandResult.Fail("Steam entry ID or executable path must be configured.", "VALIDATION_ERROR", new { failedStage = "validate_steam_path" });
        }

        _state.Status = "entering";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        // 2. Audio Switch Stage
        if (!string.IsNullOrWhiteSpace(_config.EnterAudioDevice))
        {
            var audioArgs = JsonSerializer.Serialize(new
            {
                endpointId = _config.EnterAudioDevice,
                roleScope = "all"
            }, JsonOptions);

            var audioRes = await _hostContext.InvokeCommandAsync("ezwin.audio-device", "set_default_output", audioArgs, cancellationToken);
            if (!audioRes.Success)
            {
                _state.Status = "error";
                _state.FailedStage = "switch_audio";
                _state.LastError = audioRes.Message ?? "Audio switch failed";
                PublishState();
                return CommandResult.Fail($"Failed to switch audio to enter device '{_config.EnterAudioDevice}': {audioRes.Message}", "AUDIO_SWITCH_FAILED", new { failedStage = "switch_audio" });
            }
        }

        // 3. Launch YY Stage
        var yyUri = $"yy://pd-[sid={_config.YyRoomId}&subid=0]";
        var yyArgs = JsonSerializer.Serialize(new
        {
            uri = yyUri,
            waitForProcessName = _config.YyProcessName,
            timeoutMs = 15000
        }, JsonOptions);

        var yyRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "open_uri", yyArgs, cancellationToken);
        if (!yyRes.Success)
        {
            _state.Status = "error";
            _state.FailedStage = "launch_yy";
            _state.LastError = yyRes.Message ?? "YY launch failed";
            PublishState();
            return CommandResult.Fail($"Failed to launch YY protocol '{yyUri}': {yyRes.Message}", "YY_LAUNCH_FAILED", new { failedStage = "launch_yy" });
        }

        // 4. Launch Steam / Game Stage
        var steamArgs = $"-applaunch {_config.GameAppId} {_config.GameLaunchArgs}".Trim();
        var steamPayload = JsonSerializer.Serialize(new
        {
            entryId = _config.SteamEntryId,
            arguments = steamArgs,
            waitForProcessName = _config.GameProcessName,
            timeoutMs = 15000
        }, JsonOptions);

        var steamRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "launch_app", steamPayload, cancellationToken);
        if (!steamRes.Success)
        {
            _state.Status = "error";
            _state.FailedStage = "launch_game";
            _state.LastError = steamRes.Message ?? "Game launch failed";
            PublishState();
            return CommandResult.Fail($"Failed to launch game via Steam: {steamRes.Message}", "GAME_LAUNCH_FAILED", new { failedStage = "launch_game" });
        }

        _state.Status = "running";
        _state.LastAction = "enter_esports";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        return CommandResult.Ok(new { success = true, stage = "completed" });
    }

    private async Task<CommandResult> HandleExitEsportsAsync(CancellationToken cancellationToken)
    {
        if (_hostContext == null)
        {
            return CommandResult.Fail("Plugin host context is not available.", "INVALID_HOST_STATE");
        }

        _state.Status = "exiting";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        int totalTerminated = 0;

        // 1. Terminate Game process (cs2)
        if (!string.IsNullOrWhiteSpace(_config.GameProcessName))
        {
            var termGameArgs = JsonSerializer.Serialize(new { processName = _config.GameProcessName }, JsonOptions);
            var termGameRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "terminate_process", termGameArgs, cancellationToken);
            totalTerminated += ExtractTerminatedCount(termGameRes);
        }

        // 2. Terminate YY process (YY) - NOTE: Steam is preserved (GAME-13)
        if (!string.IsNullOrWhiteSpace(_config.YyProcessName))
        {
            var termYyArgs = JsonSerializer.Serialize(new { processName = _config.YyProcessName }, JsonOptions);
            var termYyRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "terminate_process", termYyArgs, cancellationToken);
            totalTerminated += ExtractTerminatedCount(termYyRes);
        }

        // 3. Restore audio device to exitAudioDevice with roleScope = "all"
        if (!string.IsNullOrWhiteSpace(_config.ExitAudioDevice))
        {
            var restoreArgs = JsonSerializer.Serialize(new
            {
                endpointId = _config.ExitAudioDevice,
                roleScope = "all"
            }, JsonOptions);

            var restoreRes = await _hostContext.InvokeCommandAsync("ezwin.audio-device", "set_default_output", restoreArgs, cancellationToken);
            if (!restoreRes.Success)
            {
                _state.Status = "error";
                _state.FailedStage = "restore_audio";
                _state.LastError = restoreRes.Message ?? "Audio restore failed";
                PublishState();
                return CommandResult.Fail($"Failed to restore audio device '{_config.ExitAudioDevice}': {restoreRes.Message}", "AUDIO_RESTORE_FAILED", new
                {
                    terminatedCount = totalTerminated,
                    failedStage = "restore_audio"
                });
            }
        }

        _state.Status = "idle";
        _state.LastAction = "exit_esports";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        return CommandResult.Ok(new
        {
            success = true,
            terminatedCount = totalTerminated
        });
    }

    private CommandResult HandleUpdateSettings(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var root = doc.RootElement;

            if (root.TryGetProperty("yyRoomId", out var roomProp) && roomProp.ValueKind == JsonValueKind.String)
            {
                var val = roomProp.GetString();
                if (!string.IsNullOrEmpty(val) && !Regex.IsMatch(val, @"^\d+$"))
                {
                    return CommandResult.Fail("yyRoomId must be numeric.", "INVALID_ARGUMENTS");
                }
                _config.YyRoomId = val;
            }

            if (root.TryGetProperty("steamPath", out var steamProp) && steamProp.ValueKind == JsonValueKind.String)
            {
                _config.SteamPath = steamProp.GetString();
            }

            if (root.TryGetProperty("steamEntryId", out var entryProp) && entryProp.ValueKind == JsonValueKind.String)
            {
                var val = entryProp.GetString();
                if (!string.IsNullOrEmpty(val))
                {
                    _config.SteamEntryId = val;
                }
            }

            if (root.TryGetProperty("enterAudioDevice", out var enterProp) && enterProp.ValueKind == JsonValueKind.String)
            {
                _config.EnterAudioDevice = enterProp.GetString();
            }

            if (root.TryGetProperty("exitAudioDevice", out var exitProp) && exitProp.ValueKind == JsonValueKind.String)
            {
                _config.ExitAudioDevice = exitProp.GetString();
            }

            if (root.TryGetProperty("gameAppId", out var appProp) && appProp.ValueKind == JsonValueKind.String)
            {
                _config.GameAppId = appProp.GetString() ?? "730";
            }

            if (root.TryGetProperty("gameLaunchArgs", out var argsProp) && argsProp.ValueKind == JsonValueKind.String)
            {
                _config.GameLaunchArgs = argsProp.GetString() ?? "-perfectworld";
            }

            if (root.TryGetProperty("gameProcessName", out var procProp) && procProp.ValueKind == JsonValueKind.String)
            {
                _config.GameProcessName = procProp.GetString() ?? "cs2";
            }

            SyncStateFromConfig();
            PublishState();

            return CommandResult.Ok();
        }
        catch (JsonException)
        {
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
        }
    }

    private static int ExtractTerminatedCount(CommandResult result)
    {
        if (result.Data == null) return 0;
        try
        {
            var json = JsonSerializer.Serialize(result.Data);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("terminatedCount", out var countProp) && countProp.TryGetInt32(out var count))
            {
                return count;
            }
        }
        catch
        {
            // Ignore
        }
        return 0;
    }

    private void SyncStateFromConfig()
    {
        _state.YyRoomId = _config.YyRoomId;
        _state.EnterAudioDevice = _config.EnterAudioDevice;
        _state.ExitAudioDevice = _config.ExitAudioDevice;

        var options = new List<SelectOption>();
        if (!string.IsNullOrWhiteSpace(_config.EnterAudioDevice))
        {
            options.Add(new SelectOption { Label = _config.EnterAudioDevice, Value = _config.EnterAudioDevice });
        }
        if (!string.IsNullOrWhiteSpace(_config.ExitAudioDevice) && _config.ExitAudioDevice != _config.EnterAudioDevice)
        {
            options.Add(new SelectOption { Label = _config.ExitAudioDevice, Value = _config.ExitAudioDevice });
        }
        _state.AudioOutputDevices = options;
    }

    private void PublishState()
    {
        _hostContext?.PublishState(_state);
    }
}
