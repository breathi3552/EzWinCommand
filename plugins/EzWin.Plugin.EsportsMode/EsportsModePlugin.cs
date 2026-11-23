using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EzWin.Plugin.EsportsMode.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.EsportsMode;

public class EsportsModeConfig
{
    [JsonPropertyName("yyRoomId")]
    public string? YyRoomId { get; set; }

    [JsonPropertyName("yyPath")]
    public string? YyPath { get; set; }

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

    [JsonPropertyName("yyPath")]
    public string? YyPath { get; set; }

    [JsonPropertyName("steamPath")]
    public string? SteamPath { get; set; }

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

    private readonly IEsportsModeBackend _backend;
    private IPluginHostContext? _hostContext;
    private EsportsModeConfig _config = new();
    private readonly EsportsModePluginState _state = new();
    private string? _preEntryOutputDeviceId;

    public EsportsModePlugin() : this(CreateDefaultBackend())
    {
    }

    public EsportsModePlugin(IEsportsModeBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    private static IEsportsModeBackend CreateDefaultBackend()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WindowsEsportsModeBackend();
        }
        return new FallbackEsportsModeBackend();
    }

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            ConfigSchema = """
            {
                "type": "object",
                "properties": {
                    "yyRoomId": { "type": ["string", "null"] },
                    "yyPath": { "type": ["string", "null"] },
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
                    TimeoutSeconds = 60,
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
                    TimeoutSeconds = 60,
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
                            "yyPath": { "type": ["string", "null"] },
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
                },
                new()
                {
                    Id = "refresh_devices",
                    Title = "刷新音频设备列表",
                    Description = "从音频设备插件同步最新输出声卡列表"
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
                                    Label = "YY 房间号",
                                    Placeholder = "YY 房间号（纯数字）",
                                    DefaultValue = "$state.yyRoomId"
                                },
                                new InputNode
                                {
                                    Field = "yyPath",
                                    Label = "YY 可执行文件路径（可选）",
                                    Placeholder = "YY.exe 路径（可选，留空使用系统协议）",
                                    DefaultValue = "$state.yyPath"
                                },
                                new InputNode
                                {
                                    Field = "steamPath",
                                    Label = "Steam 路径（留空自动探测）",
                                    Placeholder = "Steam.exe 完整路径（留空自动探测）",
                                    DefaultValue = "$state.steamPath"
                                },
                                new SelectNode
                                {
                                    Field = "enterAudioDevice",
                                    Label = "进入音频设备",
                                    Value = "$state.enterAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices",
                                    Options = new List<SelectOption>(_state.AudioOutputDevices)
                                },
                                new SelectNode
                                {
                                    Field = "exitAudioDevice",
                                    Label = "退出音频设备",
                                    Value = "$state.exitAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices",
                                    Options = new List<SelectOption>(_state.AudioOutputDevices)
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
        _hostContext.PeerStateChanged += OnPeerStateChanged;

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
            "update_settings" => await HandleUpdateSettingsAsync(argsJson, cancellationToken),
            "refresh_devices" => HandleRefreshDevices(),
            _ => CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND")
        };
    }

    private CommandResult HandleRefreshDevices()
    {
        SyncStateFromConfig();
        PublishState();
        _hostContext?.NotifyCatalogChanged();
        return CommandResult.Ok("已从音频设备插件刷新设备列表。");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_hostContext != null)
        {
            _hostContext.PeerStateChanged -= OnPeerStateChanged;
        }
        return Task.CompletedTask;
    }

    private void OnPeerStateChanged(string pluginId, JsonElement state)
    {
        if (string.Equals(pluginId, "ezwin.audio-device", StringComparison.OrdinalIgnoreCase))
        {
            UpdateAudioOutputDevicesFromPeerState(state);
            PublishState();
            _hostContext?.NotifyCatalogChanged();
        }
    }

    private async Task<CommandResult> HandleEnterEsportsAsync(CancellationToken cancellationToken)
    {
        // 1. Validation Stage: YY Room ID must be numeric
        if (string.IsNullOrWhiteSpace(_config.YyRoomId) || !Regex.IsMatch(_config.YyRoomId, @"^\d+$"))
        {
            _state.Status = "error";
            _state.FailedStage = "validate_yy_room_id";
            _state.LastError = "YY 房间号必须为纯数字字符串。";
            PublishState();
            return CommandResult.Fail("YY 房间号必须为纯数字字符串。", "VALIDATION_ERROR", new { failedStage = "validate_yy_room_id" });
        }

        // 2. Validation Stage: Resolve Steam Path (decoupled, supports auto-detecting from registry)
        bool hasExplicitEmptySteamPath = _config.SteamPath != null && string.IsNullOrWhiteSpace(_config.SteamPath);
        bool hasValidSteamPath = !string.IsNullOrWhiteSpace(_config.SteamPath);
        bool hasValidSteamEntry = !string.IsNullOrWhiteSpace(_config.SteamEntryId);

        string? resolvedSteamPath = hasValidSteamPath ? _config.SteamPath : null;

        if (hasExplicitEmptySteamPath)
        {
            _state.Status = "error";
            _state.FailedStage = "validate_steam_path";
            _state.LastError = "必须配置 Steam 启动条目或可执行文件路径。";
            PublishState();
            return CommandResult.Fail("必须配置 Steam 启动条目或可执行文件路径。", "VALIDATION_ERROR", new { failedStage = "validate_steam_path" });
        }

        if (!hasValidSteamPath && !hasValidSteamEntry)
        {
            _state.Status = "error";
            _state.FailedStage = "validate_steam_path";
            _state.LastError = "必须配置 Steam 启动条目或可执行文件路径。";
            PublishState();
            return CommandResult.Fail("必须配置 Steam 启动条目或可执行文件路径。", "VALIDATION_ERROR", new { failedStage = "validate_steam_path" });
        }

        _state.Status = "entering";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        // Snapshot pre-entry default audio device before switching
        if (_hostContext != null)
        {
            var audioState = _hostContext.GetPeerPluginState("ezwin.audio-device");
            if (audioState.HasValue && audioState.Value.ValueKind == JsonValueKind.Object)
            {
                if (audioState.Value.TryGetProperty("defaultOutputId", out var defOutElem) &&
                    defOutElem.ValueKind == JsonValueKind.String)
                {
                    _preEntryOutputDeviceId = defOutElem.GetString();
                }
                else if (audioState.Value.TryGetProperty("defaultOutputDeviceId", out var defOutDevElem) &&
                         defOutDevElem.ValueKind == JsonValueKind.String)
                {
                    _preEntryOutputDeviceId = defOutDevElem.GetString();
                }
            }
        }

        // 3. Audio Switch Stage
        if (!string.IsNullOrWhiteSpace(_config.EnterAudioDevice))
        {
            if (_hostContext != null)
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
                    return CommandResult.Fail($"切换到进入设备 '{_config.EnterAudioDevice}' 失败：{audioRes.Message}", "AUDIO_SWITCH_FAILED", new { failedStage = "switch_audio" });
                }
            }
        }

        // 4. Launch YY Stage (Cold/Warm start sequence per GAME-05~08)
        // If YyPath is configured and YY process is not running, pre-launch it for reliable cold start
        if (!string.IsNullOrWhiteSpace(_config.YyPath) && File.Exists(_config.YyPath))
        {
            if (!_backend.IsProcessRunning(_config.YyProcessName))
            {
                _backend.LaunchProcess(_config.YyPath);
                await _backend.WaitForProcessAsync(_config.YyProcessName, TimeSpan.FromMilliseconds(2000), cancellationToken);
            }
        }

        var yyUri = $"yy://join:room_id={_config.YyRoomId}&sub_room_id={_config.YyRoomId}/";
        var yyArgs = JsonSerializer.Serialize(new
        {
            uri = yyUri,
            waitForProcessName = _config.YyProcessName,
            timeoutMs = 15000
        }, JsonOptions);

        if (_hostContext != null)
        {
            var yyRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "open_uri", yyArgs, cancellationToken);
            if (!yyRes.Success)
            {
                _state.Status = "error";
                _state.FailedStage = "launch_yy";
                _state.LastError = yyRes.Message ?? "YY 启动失败";
                PublishState();
                return CommandResult.Fail($"唤起 YY 进房失败: {yyRes.Message}", "YY_LAUNCH_FAILED", new { failedStage = "launch_yy" });
            }
        }
        else
        {
            if (!_backend.OpenUri(yyUri))
            {
                _state.Status = "error";
                _state.FailedStage = "launch_yy";
                _state.LastError = "无法打开 YY 进房协议链接";
                PublishState();
                return CommandResult.Fail("唤起 YY 进房失败", "YY_LAUNCH_FAILED", new { failedStage = "launch_yy" });
            }
        }

        // 5. Launch Steam / Game Stage (Do NOT wait for cs2 to load; command delivery is success per GAME-16)
        var steamArgs = $"-applaunch {_config.GameAppId} {_config.GameLaunchArgs}".Trim();
        if (_hostContext != null && !string.IsNullOrWhiteSpace(_config.SteamEntryId))
        {
            var steamPayload = JsonSerializer.Serialize(new
            {
                entryId = _config.SteamEntryId,
                arguments = steamArgs
            }, JsonOptions);

            var steamRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "launch_app", steamPayload, cancellationToken);
            if (!steamRes.Success)
            {
                _state.Status = "error";
                _state.FailedStage = "launch_game";
                _state.LastError = steamRes.Message ?? "游戏启动失败";
                PublishState();
                return CommandResult.Fail($"通过 Steam 启动游戏失败: {steamRes.Message}", "GAME_LAUNCH_FAILED", new { failedStage = "launch_game" });
            }
        }
        else
        {
            resolvedSteamPath ??= _backend.DetectSteamPath();
            if (string.IsNullOrWhiteSpace(resolvedSteamPath) || !_backend.LaunchProcess(resolvedSteamPath, steamArgs))
            {
                _state.Status = "error";
                _state.FailedStage = "launch_game";
                _state.LastError = "启动 Steam 失败";
                PublishState();
                return CommandResult.Fail("启动 Steam 失败", "GAME_LAUNCH_FAILED", new { failedStage = "launch_game" });
            }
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
        _state.Status = "exiting";
        _state.FailedStage = null;
        _state.LastError = null;
        PublishState();

        int totalTerminated = 0;

        // 1. Terminate Game process (cs2)
        if (!string.IsNullOrWhiteSpace(_config.GameProcessName))
        {
            if (_hostContext != null)
            {
                var termGameArgs = JsonSerializer.Serialize(new { processName = _config.GameProcessName }, JsonOptions);
                var termGameRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "terminate_process", termGameArgs, cancellationToken);
                totalTerminated += ExtractTerminatedCount(termGameRes);
            }
            else
            {
                totalTerminated += _backend.TerminateProcessesByName(_config.GameProcessName);
            }
        }

        // 2. Terminate YY process (YY) - NOTE: Steam is preserved (GAME-13)
        if (!string.IsNullOrWhiteSpace(_config.YyProcessName))
        {
            if (_hostContext != null)
            {
                var termYyArgs = JsonSerializer.Serialize(new { processName = _config.YyProcessName }, JsonOptions);
                var termYyRes = await _hostContext.InvokeCommandAsync("ezwin.application-launcher", "terminate_process", termYyArgs, cancellationToken);
                totalTerminated += ExtractTerminatedCount(termYyRes);
            }
            else
            {
                totalTerminated += _backend.TerminateProcessesByName(_config.YyProcessName);
            }
        }

        // 3. Restore audio device to exitAudioDevice or pre-entry device with roleScope = "all"
        var targetRestoreDevice = !string.IsNullOrWhiteSpace(_config.ExitAudioDevice)
            ? _config.ExitAudioDevice
            : _preEntryOutputDeviceId;
        if (!string.IsNullOrWhiteSpace(targetRestoreDevice))
        {
            if (_hostContext != null)
            {
                var restoreArgs = JsonSerializer.Serialize(new
                {
                    endpointId = targetRestoreDevice,
                    roleScope = "all"
                }, JsonOptions);

                var restoreRes = await _hostContext.InvokeCommandAsync("ezwin.audio-device", "set_default_output", restoreArgs, cancellationToken);
                if (!restoreRes.Success)
                {
                    _state.Status = "error";
                    _state.FailedStage = "restore_audio";
                    _state.LastError = restoreRes.Message ?? "Audio restore failed";
                    PublishState();
                    return CommandResult.Fail($"恢复退出音频设备 '{targetRestoreDevice}' 失败：{restoreRes.Message}", "AUDIO_RESTORE_FAILED", new
                    {
                        terminatedCount = totalTerminated,
                        failedStage = "restore_audio"
                    });
                }
            }
        }
        _preEntryOutputDeviceId = null;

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

    private async Task<CommandResult> HandleUpdateSettingsAsync(string? argsJson, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var root = doc.RootElement;

            if (root.TryGetProperty("yyRoomId", out var roomProp))
            {
                if (roomProp.ValueKind == JsonValueKind.String)
                {
                    var val = roomProp.GetString();
                    if (!string.IsNullOrEmpty(val) && !Regex.IsMatch(val, @"^\d+$"))
                    {
                        return CommandResult.Fail("YY 房间号必须为纯数字字符串。", "INVALID_ARGUMENTS");
                    }
                    _config.YyRoomId = val;
                }
                else if (roomProp.ValueKind == JsonValueKind.Null)
                {
                    _config.YyRoomId = null;
                }
            }

            if (root.TryGetProperty("yyPath", out var yyPathProp))
            {
                _config.YyPath = yyPathProp.ValueKind == JsonValueKind.String ? yyPathProp.GetString() : null;
            }

            if (root.TryGetProperty("steamPath", out var steamProp))
            {
                _config.SteamPath = steamProp.ValueKind == JsonValueKind.String ? steamProp.GetString() : null;
            }

            if (root.TryGetProperty("steamEntryId", out var entryProp) && entryProp.ValueKind == JsonValueKind.String)
            {
                var val = entryProp.GetString();
                if (!string.IsNullOrEmpty(val))
                {
                    _config.SteamEntryId = val;
                }
            }

            if (root.TryGetProperty("enterAudioDevice", out var enterProp))
            {
                _config.EnterAudioDevice = enterProp.ValueKind == JsonValueKind.String ? enterProp.GetString() : null;
            }

            if (root.TryGetProperty("exitAudioDevice", out var exitProp))
            {
                _config.ExitAudioDevice = exitProp.ValueKind == JsonValueKind.String ? exitProp.GetString() : null;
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

            if (_hostContext != null)
            {
                var configElem = JsonSerializer.SerializeToElement(_config, JsonOptions);
                await _hostContext.SaveConfigAsync(configElem, cancellationToken);
                _hostContext.NotifyCatalogChanged();
            }

            return CommandResult.Ok();
        }
        catch (JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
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
        _state.YyPath = _config.YyPath;
        _state.SteamPath = _config.SteamPath;
        _state.EnterAudioDevice = _config.EnterAudioDevice;
        _state.ExitAudioDevice = _config.ExitAudioDevice;

        var peerState = _hostContext?.GetPeerPluginState("ezwin.audio-device");
        if (peerState.HasValue && peerState.Value.ValueKind == JsonValueKind.Object)
        {
            UpdateAudioOutputDevicesFromPeerState(peerState.Value);
        }
        else
        {
            EnsureConfiguredDevicesInList();
        }
    }

    private void UpdateAudioOutputDevicesFromPeerState(JsonElement peerState)
    {
        var options = new List<SelectOption>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (peerState.TryGetProperty("outputDevices", out var outProp) && outProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in outProp.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : name;
                if (!string.IsNullOrWhiteSpace(name) && seenNames.Add(name))
                {
                    options.Add(new SelectOption { Label = name, Value = name });
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(_config.EnterAudioDevice) && seenNames.Add(_config.EnterAudioDevice))
        {
            options.Add(new SelectOption { Label = _config.EnterAudioDevice, Value = _config.EnterAudioDevice });
        }

        if (!string.IsNullOrWhiteSpace(_config.ExitAudioDevice) && seenNames.Add(_config.ExitAudioDevice))
        {
            options.Add(new SelectOption { Label = _config.ExitAudioDevice, Value = _config.ExitAudioDevice });
        }

        _state.AudioOutputDevices = options;
    }

    private void EnsureConfiguredDevicesInList()
    {
        var options = new List<SelectOption>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var opt in _state.AudioOutputDevices)
        {
            if (!string.IsNullOrWhiteSpace(opt.Value) && seenNames.Add(opt.Value))
            {
                options.Add(opt);
            }
        }

        if (!string.IsNullOrWhiteSpace(_config.EnterAudioDevice) && seenNames.Add(_config.EnterAudioDevice))
        {
            options.Add(new SelectOption { Label = _config.EnterAudioDevice, Value = _config.EnterAudioDevice });
        }

        if (!string.IsNullOrWhiteSpace(_config.ExitAudioDevice) && seenNames.Add(_config.ExitAudioDevice))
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
