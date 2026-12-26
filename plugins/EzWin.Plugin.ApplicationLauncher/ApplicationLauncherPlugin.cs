using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EzWin.Plugin.ApplicationLauncher.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.ApplicationLauncher;

public class AppLauncherConfig
{
    internal const string SteamUri = "steam://open/main";
    internal const string YyRoomUriTemplate = "yy://join:room_id={roomId}&sub_room_id={roomId}/";

    [JsonPropertyName("entries")]
    public List<AppEntryConfig> Entries { get; set; } = CreateDefaultEntries();

    public static List<AppEntryConfig> CreateDefaultEntries() => new()
    {
        new()
        {
            Id = "notepad",
            Name = "Windows 记事本",
            ExecutablePath = Path.Combine(Environment.SystemDirectory, "notepad.exe"),
            ProcessName = "notepad"
        },
        new()
        {
            Id = "calc",
            Name = "Windows 计算器",
            ExecutablePath = Path.Combine(Environment.SystemDirectory, "calc.exe"),
            ProcessName = "CalculatorApp"
        },
        new()
        {
            Id = "steam",
            Name = "Steam 客户端",
            Uri = SteamUri,
            ProcessName = "steam"
        },
        new()
        {
            Id = "yy",
            Name = "YY 语音",
            Uri = YyRoomUriTemplate,
            ProcessName = "YY"
        },
        new()
        {
            Id = "cs2",
            Name = "Counter-Strike 2",
            ProcessName = "cs2"
        }
    };
}

public class AppEntryConfig
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("executablePath")]
    public string? ExecutablePath { get; set; }

    [JsonPropertyName("uri")]
    public string? Uri { get; set; }

    [JsonPropertyName("arguments")]
    public string? Arguments { get; set; }

    [JsonPropertyName("processName")]
    public string? ProcessName { get; set; }
}

public class AppLauncherPluginState
{
    [JsonPropertyName("entries")]
    public List<AppEntryStatusDto> Entries { get; set; } = new();

    [JsonPropertyName("selectedEntryId")]
    public string? SelectedEntryId { get; set; }

    [JsonPropertyName("lastAction")]
    public string? LastAction { get; set; }

    [JsonPropertyName("lastResult")]
    public string? LastResult { get; set; }
}

public class AppEntryStatusDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value => Id;

    [JsonPropertyName("label")]
    public string Label => Name;

    [JsonPropertyName("processName")]
    public string? ProcessName { get; set; }

    [JsonPropertyName("isRunning")]
    public bool IsRunning { get; set; }
}

public class ApplicationLauncherPlugin : IPlugin
{
    private const int MaxWaitMs = 15000;
    private const string DefaultSteamGameArguments = "-applaunch 730 -perfectworld";
    private static readonly Regex YyRoomUri = new(
        @"\Ayy://join:room_id=([0-9]+)&sub_room_id=\1/\z", RegexOptions.CultureInvariant);

    private readonly IProcessLauncherBackend _backend;
    private IPluginHostContext? _hostContext;
    private AppLauncherConfig _config = new();
    private readonly AppLauncherPluginState _state = new();

    public ApplicationLauncherPlugin() : this(CreateDefaultBackend())
    {
    }

    public ApplicationLauncherPlugin(IProcessLauncherBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    private static IProcessLauncherBackend CreateDefaultBackend()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WindowsProcessLauncherBackend();
        }
        return new FallbackProcessLauncherBackend();
    }

    public PluginDescriptor Describe()
    {
        var entries = _config.Entries;
        var actionRows = new List<UiNode>(entries.Count);
        bool hasLaunchableEntry = false;
        foreach (var entry in entries)
        {
            var children = new List<UiNode>
            {
                new TextNode { Value = entry.Name, Variant = "subtitle" }
            };
            if (CanLaunch(entry))
            {
                hasLaunchableEntry = true;
                children.Add(new ButtonNode
                {
                    Label = "启动",
                    Variant = "primary",
                    Command = "launch_app",
                    Args = new { entryId = entry.Id }
                });
            }
            if (entry.ProcessName != null)
            {
                children.Add(new ButtonNode
                {
                    Label = $"关闭同名进程：{entry.ProcessName}",
                    Variant = "secondary",
                    Command = "terminate_process",
                    Args = new { processName = entry.ProcessName }
                });
            }
            actionRows.Add(new RowNode { Gap = "8px", Align = "center", Children = children });
        }

        var shortcutRow = hasLaunchableEntry ? new RowNode
        {
            Gap = "8px",
            Align = "center",
            Children = new List<UiNode>
            {
                new SelectNode
                {
                    Field = "entryId",
                    Label = "快捷启动",
                    Value = "$state.selectedEntryId",
                    OptionsBinding = "$state.entries"
                },
                new ButtonNode
                {
                    Label = "启动选中应用",
                    Variant = "primary",
                    Command = "launch_app"
                }
            }
        } : null;

        var section = new SectionNode
        {
            Title = "受管应用",
            Collapsible = true,
            Collapsed = hasLaunchableEntry,
            Children = actionRows.Count > 0 ? actionRows : [new TextNode { Value = "尚未登记受管应用" }]
        };

        return new PluginDescriptor
        {
            ConfigSchema = $$"""
            {
                "type": "object",
                "properties": {
                    "entries": {
                        "type": "array",
                        "default": {{JsonSerializer.Serialize(AppLauncherConfig.CreateDefaultEntries())}},
                        "items": {
                            "type": "object",
                            "properties": {
                                "id": { "type": "string" },
                                "name": { "type": "string" },
                                "executablePath": { "type": ["string", "null"] },
                                "uri": { "type": ["string", "null"] },
                                "arguments": { "type": ["string", "null"] },
                                "processName": { "type": ["string", "null"], "description": "关闭操作会尝试结束当前 Windows 会话中登记的同名进程，不限于通过本插件启动的实例。若只需关闭，可将可执行文件路径和协议链接留空。" }
                            },
                            "required": ["id", "name"]
                        }
                    }
                }
            }
            """,
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "launch_app",
                    Title = "启动应用程序",
                    Description = "启动允许直接启动的受管应用",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {
                            "entryId": { "type": "string" },
                            "arguments": { "type": "string" },
                            "expectedExecutablePath": { "type": "string" },
                            "waitForProcessName": { "type": "string" },
                            "timeoutMs": { "type": "integer", "minimum": 1, "maximum": 15000 }
                        },
                        "required": ["entryId"]
                    }
                    """
                },
                new()
                {
                    Id = "open_uri",
                    Title = "打开协议链接",
                    Description = "校验并唤起已登记的 URI 链接",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {
                            "uri": { "type": "string" },
                            "expectedExecutablePath": { "type": "string" },
                            "waitForProcessName": { "type": "string" },
                            "timeoutMs": { "type": "integer", "minimum": 1, "maximum": 15000 }
                        },
                        "required": ["uri"]
                    }
                    """
                },
                new()
                {
                    Id = "terminate_process",
                    Title = "关闭同名进程",
                    Description = "尝试关闭当前 Windows 会话中与登记进程名相同的进程，不限于本次启动的实例",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "additionalProperties": false,
                        "properties": {
                            "processName": { "type": "string" }
                        },
                        "required": ["processName"]
                    }
                    """
                }
            },
            Ui = new UiDescriptor
            {
                Root = new ColumnNode
                {
                    Children = shortcutRow != null ? [shortcutRow, section] : [section]
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _hostContext = hostContext;
        ApplyConfigJson(hostContext.GetConfigJson());
        RefreshState();
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        ApplyConfigJson(configJson);
        // Publish new options before clients fetch the revised descriptor.
        RefreshState();
        _hostContext?.NotifyCatalogChanged();
        return Task.CompletedTask;
    }

    private void ApplyConfigJson(string? configJson)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(configJson))
            {
                _config = new AppLauncherConfig();
                return;
            }

            var parsed = JsonSerializer.Deserialize<AppLauncherConfig>(configJson);
            if (parsed?.Entries == null) throw new JsonException("entries 必须为数组。");
            if (parsed.Entries.Count > 0) parsed.Entries = SanitizeEntries(parsed.Entries);
            else parsed.Entries = AppLauncherConfig.CreateDefaultEntries();
            _config = parsed;
        }
        catch (JsonException ex)
        {
            _config = new AppLauncherConfig { Entries = [] };
            _hostContext?.ReportFault("受管应用配置无效。", ex);
        }
    }

    private static List<AppEntryConfig> SanitizeEntries(List<AppEntryConfig> rawEntries)
    {
        var sanitized = new List<AppEntryConfig>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in rawEntries)
        {
            if (entry == null)
            {
                continue;
            }

            var id = NonEmpty(entry.Id);
            var path = NonEmpty(entry.ExecutablePath);
            var uri = NonEmpty(entry.Uri);
            var processName = NormalizeProcessName(entry.ProcessName);
            if (id == null || (path == null && uri == null && processName == null))
            {
                continue;
            }

            // 去重：保留首次出现的合法条目，忽略后续重复 id
            if (!seenIds.Add(id))
            {
                continue;
            }

            var name = NonEmpty(entry.Name) ?? id;

            sanitized.Add(new AppEntryConfig
            {
                Id = id,
                Name = name,
                ExecutablePath = path,
                Uri = uri,
                Arguments = NonEmpty(entry.Arguments),
                ProcessName = processName
            });
        }

        return sanitized;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (commandId is not ("launch_app" or "open_uri" or "terminate_process"))
        {
            return CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND");
        }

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
            var args = doc.RootElement;
            if (!ValidArguments(commandId, args, out var timeout))
            {
                return CommandResult.Fail("参数无效，请检查受管应用的登记信息。", "INVALID_ARGUMENTS");
            }

            return commandId switch
            {
                "launch_app" => await LaunchAppAsync(args, timeout, cancellationToken),
                "open_uri" => await OpenUriAsync(args, timeout, cancellationToken),
                _ => await TerminateProcessAsync(args, cancellationToken)
            };
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _hostContext = null;
        return Task.CompletedTask;
    }

    private static bool ValidArguments(string commandId, JsonElement args, out TimeSpan timeout)
    {
        timeout = TimeSpan.FromMilliseconds(MaxWaitMs);
        if (args.ValueKind != JsonValueKind.Object) return false;

        foreach (var property in args.EnumerateObject())
        {
            if (property.Name == "timeoutMs" && commandId != "terminate_process")
            {
                if (property.Value.ValueKind != JsonValueKind.Number ||
                    !property.Value.TryGetInt32(out var milliseconds) ||
                    milliseconds is < 1 or > MaxWaitMs)
                {
                    return false;
                }
                timeout = TimeSpan.FromMilliseconds(milliseconds);
                continue;
            }
            if (property.Value.ValueKind != JsonValueKind.String) return false;
            if (commandId switch
            {
                "launch_app" => property.Name is not ("entryId" or "arguments" or "expectedExecutablePath" or "waitForProcessName"),
                "open_uri" => property.Name is not ("uri" or "expectedExecutablePath" or "waitForProcessName"),
                _ => property.Name != "processName"
            })
            {
                return false;
            }
        }
        return true;
    }

    private async Task<CommandResult> LaunchAppAsync(JsonElement args, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var entryId = NonEmpty(GetString(args, "entryId"));
        if (entryId == null) return CommandResult.Fail("缺少 entryId 参数。", "INVALID_ARGUMENTS");

        var entry = _config.Entries.Find(e => string.Equals(e.Id, entryId, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return CommandResult.Fail($"找不到 ID 为 '{entryId}' 的受管应用。", "ENTRY_NOT_FOUND");
        if (!CanLaunch(entry)) return CommandResult.Fail("此受管应用未配置为可直接启动。", "INVALID_ENTRY");
        if (!TryGetWaitProcess(args, entry, out var waitProcess)) return ProcessNotAllowed();

        var arguments = GetString(args, "arguments");
        var expectedPath = NonEmpty(GetString(args, "expectedExecutablePath"));
        var targetPath = entry.ExecutablePath;
        var targetUri = entry.Uri != AppLauncherConfig.YyRoomUriTemplate ? entry.Uri : null;

        // The built-in game invocation is a single fixed profile for the registered Steam executable.
        // All other executable arguments must come verbatim from local configuration.
        if (arguments != null && !string.Equals(arguments, entry.Arguments, StringComparison.Ordinal))
        {
            if (entry.Arguments != null || targetUri != AppLauncherConfig.SteamUri || arguments != DefaultSteamGameArguments)
            {
                return CommandResult.Fail("不能覆盖受管应用登记的启动参数。", "INVALID_ARGUMENTS");
            }
            if (!_backend.ValidateUriHandler("steam", out var steamExecutable, out var handlerError))
            {
                return CommandResult.Fail(handlerError ?? "Steam 协议未注册。", "URI_HANDLER_NOT_AVAILABLE");
            }
            if (steamExecutable == null || !string.Equals(Path.GetFileName(steamExecutable.Replace('\\', '/')), "steam.exe", StringComparison.OrdinalIgnoreCase) ||
                (targetPath != null && !PathsMatch(targetPath, steamExecutable)))
            {
                return CommandResult.Fail("受管应用中配置的 Steam 路径与系统登记的 Steam 客户端路径不一致。", "INVALID_ENTRY");
            }
            targetPath = steamExecutable;
        }
        var targetArguments = arguments ?? entry.Arguments;

        if (targetPath == null)
        {
            if (targetArguments != null) return CommandResult.Fail("带启动参数的受管应用必须配置可执行文件。", "INVALID_ENTRY");
            return await OpenWhitelistedUriAsync(targetUri!, expectedPath, waitProcess, timeout, cancellationToken, "launch_app");
        }
        if (expectedPath != null && !PathsMatch(targetPath, expectedPath))
        {
            return CommandResult.Fail("可执行文件路径与受管应用登记的路径不一致。", "INVALID_ENTRY");
        }
        var launchResult = _backend.LaunchExecutable(targetPath, targetArguments);
        if (!launchResult.Success)
        {
            // Never turn a failed game or parameterized launch into an unrelated URI success.
            if (targetUri != null && targetArguments == null && expectedPath == null)
            {
                return await OpenWhitelistedUriAsync(targetUri, null, waitProcess, timeout, cancellationToken, "launch_app");
            }
            return FailAction("launch_app", launchResult.Error ?? "启动可执行程序失败。", "LAUNCH_FAILED");
        }

        var waitError = await WaitForProcessAsync(waitProcess, timeout, cancellationToken);
        if (waitError != null) return FailAction("launch_app", waitError, "PROCESS_TIMEOUT");
        ReportAction("launch_app", "Success");
        return CommandResult.Ok(new { success = true, processId = launchResult.ProcessId, executablePath = targetPath });
    }

    private Task<CommandResult> OpenUriAsync(JsonElement args, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var uri = GetString(args, "uri");
        if (uri == null || GetUriScheme(uri) == null)
            return Task.FromResult(CommandResult.Fail("URI 格式错误。", "INVALID_ARGUMENTS"));

        var isYyRoom = YyRoomUri.IsMatch(uri);
        var entry = _config.Entries.Find(e => e.Uri != null &&
            (e.Uri == AppLauncherConfig.YyRoomUriTemplate ? isYyRoom : string.Equals(e.Uri, uri, StringComparison.Ordinal)));
        if (entry == null)
            return Task.FromResult(CommandResult.Fail("此链接未登记为受管应用的可用链接。", "URI_NOT_ALLOWED"));
        if (!TryGetWaitProcess(args, entry, out var waitProcess)) return Task.FromResult(ProcessNotAllowed());

        return OpenWhitelistedUriAsync(uri, NonEmpty(GetString(args, "expectedExecutablePath")), waitProcess,
            timeout, cancellationToken, "open_uri", entry.ExecutablePath);
    }

    private async Task<CommandResult> OpenWhitelistedUriAsync(string uri, string? expectedPath, string? waitProcess,
        TimeSpan timeout, CancellationToken cancellationToken, string action, string? registeredPath = null)
    {
        var scheme = GetUriScheme(uri);
        if (scheme == null) return FailAction(action, "URI 格式错误。", "INVALID_ARGUMENTS");
        if (!_backend.ValidateUriHandler(scheme, out var handlerPath, out var error))
            return FailAction(action, error ?? "没有已登记的有效 URI 处理程序。", "URI_HANDLER_NOT_AVAILABLE");
        if ((expectedPath != null && !PathsMatch(handlerPath, expectedPath)) ||
            (registeredPath != null && !PathsMatch(handlerPath, registeredPath)))
            return FailAction(action, "实际协议处理程序与登记路径不一致。", "INVALID_ENTRY");

        var result = _backend.OpenUri(uri);
        if (!result.Success) return FailAction(action, result.Error ?? "打开 URI 失败。", "OPEN_URI_FAILED");

        var waitError = await WaitForProcessAsync(waitProcess, timeout, cancellationToken);
        if (waitError != null) return FailAction(action, waitError, "PROCESS_TIMEOUT");
        ReportAction(action, "Success");
        return action == "open_uri"
            ? CommandResult.Ok(new { success = true, uri })
            : CommandResult.Ok(new { success = true, processId = result.ProcessId, executablePath = (string?)null });
    }

    private async Task<CommandResult> TerminateProcessAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var processName = NormalizeProcessName(GetString(args, "processName"));
        if (processName == null) return CommandResult.Fail("进程名称无效。", "INVALID_ARGUMENTS");
        if (!_config.Entries.Exists(e => string.Equals(e.ProcessName, processName, StringComparison.OrdinalIgnoreCase)))
            return ProcessNotAllowed();

        var termination = await _backend.TerminateProcessByNameAsync(processName, cancellationToken);
        var data = new { processName, terminatedCount = termination.Count };
        if (termination.Error != null)
        {
            ReportAction("terminate_process", termination.Error);
            return CommandResult.Fail(termination.Error, "TERMINATE_FAILED", data);
        }
        ReportAction("terminate_process", $"已结束 {termination.Count} 个 {processName} 进程。");
        return CommandResult.Ok(data);
    }

    private async Task<string?> WaitForProcessAsync(string? processName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (processName == null || await _backend.WaitForProcessAsync(processName, timeout, cancellationToken)) return null;
        return $"进程 '{processName}' 在 {timeout.TotalMilliseconds:0} 毫秒内未出现。";
    }

    private static bool TryGetWaitProcess(JsonElement args, AppEntryConfig entry, out string? processName)
    {
        var requested = GetString(args, "waitForProcessName");
        processName = requested == null ? null : NormalizeProcessName(requested);
        return requested == null ||
            (processName != null && string.Equals(entry.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
    }

    private static CommandResult ProcessNotAllowed() =>
        CommandResult.Fail("此进程名未在对应的受管应用中登记。", "PROCESS_NOT_ALLOWED");

    private static bool CanLaunch(AppEntryConfig entry) =>
        entry.ExecutablePath != null || (entry.Uri != null && entry.Uri != AppLauncherConfig.YyRoomUriTemplate);

    private static bool PathsMatch(string? path, string expected)
    {
        if (path == null) return false;
        // Windows registry and configuration may use different path separators.
        return string.Equals(path.Replace('/', '\\'), expected.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetUriScheme(string uri)
    {
        var colon = uri.IndexOf(':');
        if (colon <= 1 || uri.Any(char.IsControl)) return null;
        var scheme = uri[..colon];
        return Uri.CheckSchemeName(scheme) && !scheme.Equals("file", StringComparison.OrdinalIgnoreCase) ? scheme : null;
    }

    private static string? NormalizeProcessName(string? name)
    {
        name = NonEmpty(name);
        if (name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true) name = name[..^4];
        return string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
               name.Any(c => c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c))
            ? null : name;
    }

    private static string? GetString(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private CommandResult FailAction(string action, string message, string code)
    {
        ReportAction(action, message);
        return CommandResult.Fail(message, code);
    }

    private void ReportAction(string action, string result)
    {
        _state.LastAction = action;
        _state.LastResult = result;
        RefreshState();
    }

    private void RefreshState()
    {
        var entries = _config.Entries;
        _state.Entries = entries.Where(CanLaunch).Select(e => new AppEntryStatusDto
        {
            Id = e.Id,
            Name = e.Name,
            ProcessName = e.ProcessName,
            IsRunning = !string.IsNullOrWhiteSpace(e.ProcessName) && _backend.IsProcessRunning(e.ProcessName)
        }).ToList();

        if (string.IsNullOrWhiteSpace(_state.SelectedEntryId) ||
            !_state.Entries.Any(e => string.Equals(e.Id, _state.SelectedEntryId, StringComparison.OrdinalIgnoreCase)))
        {
            _state.SelectedEntryId = _state.Entries.FirstOrDefault()?.Id;
        }

        _hostContext?.PublishState(_state);
    }
}
