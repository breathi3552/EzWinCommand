using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.EsportsMode;

public record EsportsModeConfig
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

public record EsportsModePluginState
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "idle";

    [JsonPropertyName("statusText")]
    public string StatusText => Status switch
    {
        "entering" => "正在进入电竞模式…",
        "exiting" => "正在退出电竞模式…",
        "running" => "已进入电竞模式（YY 进房请求已提交）",
        "error" => LastError ?? "操作失败",
        _ => "未进入电竞模式"
    };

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
    private const string AudioPlugin = "ezwin.audio-device";
    private const string LauncherPlugin = "ezwin.application-launcher";
    private static readonly JsonSerializerOptions InvocationOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _stateLock = new();
    private IPluginHostContext? _hostContext;
    private EsportsModeConfig _config = new();
    private EsportsModePluginState _state = new();
    private List<SelectOption> _audioOutputs = [];

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            ConfigSchema = """
            {
                "type": "object",
                "properties": {
                    "yyRoomId": { "type": ["string", "null"], "pattern": "^[0-9]*(?![\\s\\S])" },
                    "yyPath": { "type": ["string", "null"], "description": "可选，必须与系统登记的 YY 协议处理程序路径一致。" },
                    "steamPath": { "type": ["string", "null"], "description": "可选，必须与受管应用配置或系统登记中的 Steam 客户端路径一致；留空自动查找。" },
                    "steamEntryId": { "type": "string", "default": "steam", "description": "Steam 对应的受管应用 ID。" },
                    "gameAppId": { "type": "string", "default": "730" },
                    "gameLaunchArgs": { "type": "string", "default": "-perfectworld", "description": "非默认的游戏启动参数需要在应用启动器中登记完整参数。" },
                    "gameProcessName": { "type": "string", "default": "cs2" },
                    "yyProcessName": { "type": "string", "default": "YY" },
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
                    Description = "切换到配置的进入输出设备，提交 YY 进房请求，再通过 Steam 启动游戏",
                    TimeoutSeconds = 60,
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {}
                    }
                    """
                },
                new()
                {
                    Id = "exit_esports",
                    Title = "退出电竞模式",
                    Description = "尝试关闭游戏和 YY 的登记进程，切换到配置的退出输出设备，保留 Steam",
                    TimeoutSeconds = 60,
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {}
                    }
                    """
                },
                new()
                {
                    Id = "update_settings",
                    Title = "更新电竞配置",
                    Description = "保存 YY 房间号和进出模式的音频目标",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {
                            "yyRoomId": { "type": ["string", "null"], "pattern": "^[0-9]*(?![\\s\\S])" },
                            "enterAudioDevice": { "type": ["string", "null"] },
                            "exitAudioDevice": { "type": ["string", "null"] }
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
                            Value = "$state.statusText",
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
                                new SelectNode
                                {
                                    Field = "enterAudioDevice",
                                    Label = "进入时的输出设备",
                                    Value = "$state.enterAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices"
                                },
                                new SelectNode
                                {
                                    Field = "exitAudioDevice",
                                    Label = "退出时的输出设备",
                                    Value = "$state.exitAudioDevice",
                                    OptionsBinding = "$state.audioOutputDevices"
                                },
                                new ButtonNode
                                {
                                    Label = "保存设置",
                                    Command = "update_settings"
                                },
                                new RowNode
                                {
                                    Children = new List<UiNode>
                                    {
                                        new ButtonNode { Label = "刷新音频设备", Command = "refresh_devices" }
                                    }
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
        lock (_stateLock)
        {
            _hostContext = hostContext;
            _hostContext.PeerStateChanged += OnPeerStateChanged;
            ApplyConfigJson(hostContext.GetConfigJson(), hostContext, publishInitial: true);
        }
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            if (_hostContext is { } host) ApplyConfigJson(configJson, host);
        }
        return Task.CompletedTask;
    }

    private void ApplyConfigJson(string? configJson, IPluginHostContext host, bool publishInitial = false)
    {
        try
        {
            _config = string.IsNullOrWhiteSpace(configJson)
                ? new EsportsModeConfig()
                : JsonSerializer.Deserialize<EsportsModeConfig>(configJson) ?? new EsportsModeConfig();
        }
        catch (JsonException ex)
        {
            _config = new EsportsModeConfig();
            host.ReportFault("电竞模式配置无效。", ex);
        }
        PublishConfigState(host.GetPeerPluginState(AudioPlugin), publishInitial);
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_hostContext is not { } host)
            return CommandResult.Fail("电竞模式尚未启动。", "PLUGIN_UNAVAILABLE");

        var config = _config;
        try
        {
            return commandId switch
            {
                "enter_esports" => await EnterAsync(host, config, cancellationToken),
                "exit_esports" => await ExitAsync(host, config, cancellationToken),
                "update_settings" => await UpdateSettingsAsync(host, config, argsJson, cancellationToken),
                "refresh_devices" => RefreshDevices(host),
                _ => CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND")
            };
        }
        catch (OperationCanceledException) when (commandId is "enter_esports" or "exit_esports")
        {
            FailStage("cancelled", "电竞模式操作已取消。", "CANCELLED");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            if (_hostContext is { } host) host.PeerStateChanged -= OnPeerStateChanged;
            _hostContext = null;
            _state = new EsportsModePluginState();
            _audioOutputs = [];
        }
        return Task.CompletedTask;
    }

    private CommandResult RefreshDevices(IPluginHostContext host)
    {
        var state = host.GetPeerPluginState(AudioPlugin);
        lock (_stateLock) PublishConfigState(state);
        return state.HasValue ? CommandResult.Ok() : CommandResult.Fail("音频设备插件当前不可用。", "AUDIO_UNAVAILABLE");
    }

    private void OnPeerStateChanged(string pluginId, JsonElement state)
    {
        if (!string.Equals(pluginId, AudioPlugin, StringComparison.OrdinalIgnoreCase)) return;

        lock (_stateLock)
        {
            if (_hostContext != null && !AudioOutputsUnchanged(state)) PublishConfigState(state);
        }
    }

    private async Task<CommandResult> EnterAsync(IPluginHostContext host, EsportsModeConfig config, CancellationToken cancellationToken)
    {
        var room = config.YyRoomId;
        if (!IsDigits(room))
            return FailStage("validate_yy_room_id", "YY 房间号必须为纯数字字符串。", "VALIDATION_ERROR");
        var steamEntryId = NonEmpty(config.SteamEntryId);
        if (steamEntryId == null || !IsDigits(config.GameAppId))
            return FailStage("validate_steam_path", "请配置 Steam 对应的受管应用 ID，并填写纯数字的游戏 App ID。", "VALIDATION_ERROR");
        if (NonEmpty(config.YyProcessName) == null)
            return FailStage("launch_yy", "必须配置已登记的 YY 进程名。", "VALIDATION_ERROR");

        var audioState = host.GetPeerPluginState(AudioPlugin);
        var endpointId = ResolveEndpoint(audioState, config.EnterAudioDevice);
        if (endpointId == null)
            return FailStage("switch_audio", "请为进入电竞模式选择唯一且当前可用的输出设备。", "AUDIO_SWITCH_FAILED");

        SetStatus("entering");
        var result = await SwitchAudioAsync(host, endpointId, cancellationToken);
        if (!result.Success)
            return FailStage("switch_audio", $"进入电竞模式时切换输出设备失败：{result.Message}", "AUDIO_SWITCH_FAILED");
        result = await InvokeAsync(host, LauncherPlugin, "open_uri", new
        {
            uri = $"yy://join:room_id={room}&sub_room_id={room}/",
            expectedExecutablePath = NonEmpty(config.YyPath),
            waitForProcessName = config.YyProcessName,
            timeoutMs = 15000
        }, cancellationToken);
        if (!result.Success)
        {
            var message = result.ErrorCode switch
            {
                "PROCESS_TIMEOUT" => $"已提交 YY 进房请求，但等待 YY 进程超时：{result.Message}",
                "INVALID_ARGUMENTS" or "URI_NOT_ALLOWED" or "PROCESS_NOT_ALLOWED" or "URI_HANDLER_NOT_AVAILABLE"
                    or "INVALID_ENTRY" or "OPEN_URI_FAILED" => $"提交 YY 进房请求失败：{result.Message}",
                _ => $"无法确认 YY 进房请求是否已提交，请在电脑上检查 YY：{result.Message}"
            };
            return FailStage("launch_yy", message, "YY_LAUNCH_FAILED");
        }

        result = await InvokeAsync(host, LauncherPlugin, "launch_app", new
        {
            entryId = steamEntryId,
            expectedExecutablePath = NonEmpty(config.SteamPath),
            arguments = $"-applaunch {config.GameAppId} {config.GameLaunchArgs}".TrimEnd()
        }, cancellationToken);
        if (!result.Success)
            return FailStage("launch_game", $"通过 Steam 启动游戏失败：{result.Message}", "GAME_LAUNCH_FAILED");

        SetStatus("running", "enter_esports");
        return CommandResult.Ok(new { success = true, stage = "completed" },
            "已提交 YY 进房请求和 Steam 游戏启动请求；请在电脑上确认进房和游戏加载情况。");
    }

    private async Task<CommandResult> ExitAsync(IPluginHostContext host, EsportsModeConfig config, CancellationToken cancellationToken)
    {
        SetStatus("exiting");
        int count = 0;
        var game = await TerminateAsync(config.GameProcessName);
        var yy = await TerminateAsync(config.YyProcessName);

        var audioState = host.GetPeerPluginState(AudioPlugin);
        var endpointId = ResolveEndpoint(audioState, config.ExitAudioDevice);
        var audio = endpointId == null
            ? CommandResult.Fail("请为退出电竞模式选择唯一且当前可用的输出设备。")
            : await SwitchAudioAsync(host, endpointId, cancellationToken);
        if (!game.Success) return FailStage("close_game", $"关闭游戏失败：{game.Message}", "GAME_CLOSE_FAILED", count);
        if (!yy.Success) return FailStage("close_yy", $"关闭 YY 失败：{yy.Message}", "YY_CLOSE_FAILED", count);
        if (!audio.Success) return FailStage("restore_audio", $"退出电竞模式时切换输出设备失败：{audio.Message}", "AUDIO_RESTORE_FAILED", count);

        SetStatus("idle", "exit_esports");
        return CommandResult.Ok(new { success = true, terminatedCount = count });

        async Task<CommandResult> TerminateAsync(string? configuredProcess)
        {
            var processName = NonEmpty(configuredProcess);
            if (processName == null || processName.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
                processName.Equals("steam.exe", StringComparison.OrdinalIgnoreCase))
                return CommandResult.Fail("请填写受管应用登记的进程名。退出电竞模式不会关闭 Steam。");
            var result = await InvokeAsync(host, LauncherPlugin, "terminate_process", new { processName }, cancellationToken);
            if (result.Data != null)
            {
                var data = JsonSerializer.SerializeToElement(result.Data);
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("terminatedCount", out var amount) &&
                    amount.ValueKind == JsonValueKind.Number && amount.TryGetInt32(out var terminated))
                    count += terminated;
            }
            return result;
        }
    }

    private async Task<CommandResult> UpdateSettingsAsync(IPluginHostContext host, EsportsModeConfig config,
        string? argsJson, CancellationToken cancellationToken)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(argsJson ?? "{}");
        }
        catch (JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return CommandResult.Fail("配置参数必须为对象。", "INVALID_ARGUMENTS");

            var candidate = config;
            var audioState = host.GetPeerPluginState(AudioPlugin);
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    return CommandResult.Fail("配置值必须为字符串或空值。", "INVALID_ARGUMENTS");
                var value = property.Value.GetString();
                if (property.Name == "yyRoomId")
                {
                    if (!string.IsNullOrEmpty(value) && !IsDigits(value))
                        return CommandResult.Fail("YY 房间号必须为纯数字字符串。", "INVALID_ARGUMENTS");
                    candidate = candidate with { YyRoomId = NonEmpty(value) };
                }
                else if (property.Name is "enterAudioDevice" or "exitAudioDevice")
                {
                    var previous = property.Name == "enterAudioDevice" ? config.EnterAudioDevice : config.ExitAudioDevice;
                    value = NonEmpty(value);
                    var endpointId = ResolveEndpoint(audioState, value);
                    if (value != null && endpointId == null && !string.Equals(value, previous, StringComparison.OrdinalIgnoreCase))
                        return CommandResult.Fail("请选择当前可用的输出设备。", "DEVICE_NOT_FOUND");
                    candidate = property.Name == "enterAudioDevice"
                        ? candidate with { EnterAudioDevice = endpointId ?? value }
                        : candidate with { ExitAudioDevice = endpointId ?? value };
                }
                else
                {
                    return CommandResult.Fail("此字段只允许在电脑的插件管理页内配置。", "INVALID_ARGUMENTS");
                }
            }

            if (candidate == config) return CommandResult.Ok();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await host.SaveConfigAsync(JsonSerializer.SerializeToElement(candidate), cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                host.ReportFault("无法保存电竞设置。", ex);
                return CommandResult.Fail("电竞设置保存失败；此前保存的设置未变更。", "CONFIG_SAVE_FAILED");
            }

            lock (_stateLock)
            {
                if (_hostContext == host)
                {
                    _config = candidate;
                    PublishConfigState(host.GetPeerPluginState(AudioPlugin));
                    host.NotifyCatalogChanged();
                }
            }
        }
        return CommandResult.Ok();
    }

    private static Task<CommandResult> SwitchAudioAsync(IPluginHostContext host, string endpointId, CancellationToken cancellationToken) =>
        InvokeAsync(host, AudioPlugin, "set_default_output", new { endpointId, roleScope = "all" }, cancellationToken);

    private static Task<CommandResult> InvokeAsync(IPluginHostContext host, string pluginId, string command, object args,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return host.InvokeCommandAsync(pluginId, command, JsonSerializer.Serialize(args, InvocationOptions), cancellationToken);
    }

    private static string? ResolveEndpoint(JsonElement? state, string? value) =>
        ResolveEndpoint(ReadOutputs(state), value);

    private static string? ResolveEndpoint(List<SelectOption> outputs, string? value)
    {
        value = NonEmpty(value);
        if (value == null) return null;
        string? byName = null;
        var ambiguous = false;
        foreach (var output in outputs)
        {
            if (string.Equals(output.Value, value, StringComparison.OrdinalIgnoreCase)) return output.Value;
            if (string.Equals(output.Label, value, StringComparison.Ordinal))
            {
                ambiguous |= byName != null;
                byName = output.Value;
            }
        }
        return ambiguous ? null : byName;
    }

    private static List<SelectOption> ReadOutputs(JsonElement? peerState)
    {
        var outputs = new List<SelectOption>();
        if (peerState is not { ValueKind: JsonValueKind.Object } state ||
            !state.TryGetProperty("outputDevices", out var array) || array.ValueKind != JsonValueKind.Array)
            return outputs;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in array.EnumerateArray())
        {
            var id = GetString(item, "id");
            if (!string.IsNullOrWhiteSpace(id) && id != "none" && seen.Add(id))
                outputs.Add(new SelectOption { Label = GetString(item, "name") ?? id, Value = id });
        }
        return outputs;
    }

    private bool AudioOutputsUnchanged(JsonElement state)
    {
        if (state.ValueKind != JsonValueKind.Object || !state.TryGetProperty("outputDevices", out var outputs) ||
            outputs.ValueKind != JsonValueKind.Array)
            return _audioOutputs.Count == 0;
        if (outputs.GetArrayLength() != _audioOutputs.Count) return false;

        var index = 0;
        foreach (var output in outputs.EnumerateArray())
        {
            var previous = _audioOutputs[index++];
            if (output.ValueKind != JsonValueKind.Object ||
                !output.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !id.ValueEquals(previous.Value) ||
                !output.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || !name.ValueEquals(previous.Label))
                return false;
        }
        return true;
    }

    private void PublishConfigState(JsonElement? peerState, bool publishInitial = false)
    {
        _audioOutputs = ReadOutputs(peerState);
        var outputs = new List<SelectOption>(_audioOutputs);
        var enter = ResolveEndpoint(outputs, _config.EnterAudioDevice) ?? NonEmpty(_config.EnterAudioDevice);
        var exit = ResolveEndpoint(outputs, _config.ExitAudioDevice) ?? NonEmpty(_config.ExitAudioDevice);
        var duplicates = outputs.GroupBy(option => option.Label, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < outputs.Count; i++)
        {
            var option = outputs[i];
            if (duplicates.Contains(option.Label))
                outputs[i] = new SelectOption { Value = option.Value, Label = $"{option.Label} ({option.Value})" };
        }
        AddConfiguredOption(enter);
        AddConfiguredOption(exit);
        if (!publishInitial && _state.YyRoomId == _config.YyRoomId && _state.YyPath == _config.YyPath && _state.SteamPath == _config.SteamPath &&
            _state.EnterAudioDevice == enter && _state.ExitAudioDevice == exit &&
            _state.AudioOutputDevices.Select(option => (option.Label, option.Value)).SequenceEqual(outputs.Select(option => (option.Label, option.Value))))
            return;

        PublishState(_state with
        {
            YyRoomId = _config.YyRoomId,
            YyPath = _config.YyPath,
            SteamPath = _config.SteamPath,
            EnterAudioDevice = enter,
            ExitAudioDevice = exit,
            AudioOutputDevices = outputs
        });

        void AddConfiguredOption(string? value)
        {
            if (value != null && !outputs.Exists(option => option.Value == value))
                outputs.Add(new SelectOption { Label = $"未连接：{value}", Value = value });
        }
    }

    private void SetStatus(string status, string? action = null)
    {
        lock (_stateLock)
            PublishState(_state with { Status = status, LastAction = action ?? _state.LastAction, LastError = null, FailedStage = null });
    }

    private CommandResult FailStage(string stage, string message, string code, int? terminatedCount = null)
    {
        lock (_stateLock) PublishState(_state with { Status = "error", FailedStage = stage, LastError = message });
        return terminatedCount.HasValue
            ? CommandResult.Fail(message, code, new { failedStage = stage, terminatedCount = terminatedCount.Value })
            : CommandResult.Fail(message, code, new { failedStage = stage });
    }

    private void PublishState(EsportsModePluginState state)
    {
        if (_hostContext == null) return;
        _state = state;
        _hostContext.PublishState(state);
    }

    private static string? GetString(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static bool IsDigits(string? value) =>
        value is { Length: > 0 } && value.All(static digit => digit is >= '0' and <= '9');

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
