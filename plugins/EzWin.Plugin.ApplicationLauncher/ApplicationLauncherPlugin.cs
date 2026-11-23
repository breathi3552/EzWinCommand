using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using EzWin.Plugin.ApplicationLauncher.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.ApplicationLauncher;

public class AppLauncherConfig
{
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
            ExecutablePath = @"C:\Program Files (x86)\Steam\steam.exe",
            Uri = "steam://open/main",
            ProcessName = "steam"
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
        var actionRows = new List<UiNode>();

        var entriesToRender = _config.Entries.Count > 0
            ? _config.Entries
            : AppLauncherConfig.CreateDefaultEntries();

        foreach (var entry in entriesToRender)
        {
            actionRows.Add(new RowNode
            {
                Gap = "8px",
                Align = "center",
                Children = new List<UiNode>
                {
                    new TextNode
                    {
                        Value = entry.Name,
                        Variant = "subtitle"
                    },
                    new ButtonNode
                    {
                        Label = "启动",
                        Variant = "primary",
                        Command = "launch_app",
                        Args = new { entryId = entry.Id }
                    },
                    new ButtonNode
                    {
                        Label = "关闭",
                        Variant = "secondary",
                        Command = "terminate_process",
                        Args = new { processName = entry.ProcessName ?? entry.Id }
                    }
                }
            });
        }

        var shortcutRow = new RowNode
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
        };

        var section = new SectionNode
        {
            Title = "已配置应用列表",
            Collapsible = true,
            Collapsed = true,
            Children = actionRows
        };

        return new PluginDescriptor
        {
            ConfigSchema = """
            {
                "type": "object",
                "properties": {
                    "entries": {
                        "type": "array",
                        "items": {
                            "type": "object",
                            "properties": {
                                "id": { "type": "string" },
                                "name": { "type": "string" },
                                "executablePath": { "type": "string" },
                                "uri": { "type": "string" },
                                "arguments": { "type": "string" },
                                "processName": { "type": "string" }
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
                    Description = "根据白名单条目启动应用",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "entryId": { "type": "string" },
                            "arguments": { "type": "string" },
                            "waitForProcessName": { "type": "string" },
                            "timeoutMs": { "type": "integer" }
                        },
                        "required": ["entryId"]
                    }
                    """
                },
                new()
                {
                    Id = "open_uri",
                    Title = "打开协议链接",
                    Description = "校验并唤起系统 URI 协议（如 yy://、steam://）",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "uri": { "type": "string" },
                            "waitForProcessName": { "type": "string" },
                            "timeoutMs": { "type": "integer" }
                        },
                        "required": ["uri"]
                    }
                    """
                },
                new()
                {
                    Id = "terminate_process",
                    Title = "终止进程",
                    Description = "根据进程名结束正在运行的进程",
                    ParametersSchema = """
                    {
                        "type": "object",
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
                    Children = new List<UiNode>
                    {
                        shortcutRow,
                        section
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _hostContext = hostContext;
        ApplyConfigJson(hostContext.GetConfigJson());
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        ApplyConfigJson(configJson);
        _hostContext?.NotifyCatalogChanged();
        RefreshState();
        return Task.CompletedTask;
    }

    private void ApplyConfigJson(string? configJson)
    {
        if (string.IsNullOrWhiteSpace(configJson))
        {
            _config = new AppLauncherConfig { Entries = AppLauncherConfig.CreateDefaultEntries() };
            RefreshState();
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(configJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("entries", out _))
            {
                _config = new AppLauncherConfig { Entries = AppLauncherConfig.CreateDefaultEntries() };
                RefreshState();
                return;
            }

            var parsed = JsonSerializer.Deserialize<AppLauncherConfig>(configJson);
            if (parsed != null)
            {
                _config = parsed;
                _config.Entries = SanitizeEntries(_config.Entries);
                RefreshState();
            }
        }
        catch
        {
            // Ignore invalid config
        }
    }

    private static List<AppEntryConfig> SanitizeEntries(List<AppEntryConfig>? rawEntries)
    {
        if (rawEntries == null || rawEntries.Count == 0)
        {
            return new List<AppEntryConfig>();
        }

        var sanitized = new List<AppEntryConfig>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in rawEntries)
        {
            if (entry == null)
            {
                continue;
            }

            var id = entry.Id?.Trim();
            var path = entry.ExecutablePath?.Trim();
            var uri = entry.Uri?.Trim();

            // 非法条目：缺少 id，或者既没有合法可执行路径也没有合法 URI
            if (string.IsNullOrWhiteSpace(id) || (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(uri)))
            {
                continue;
            }

            // 去重：保留首次出现的合法条目，忽略后续重复 id
            if (!seenIds.Add(id))
            {
                continue;
            }

            var name = entry.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = !string.IsNullOrWhiteSpace(path)
                    ? Path.GetFileNameWithoutExtension(path)
                    : id;
            }

            sanitized.Add(new AppEntryConfig
            {
                Id = id,
                Name = name,
                ExecutablePath = string.IsNullOrWhiteSpace(path) ? null : path,
                Uri = string.IsNullOrWhiteSpace(uri) ? null : uri,
                Arguments = entry.Arguments?.Trim(),
                ProcessName = entry.ProcessName?.Trim()
            });
        }

        return sanitized;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        return commandId switch
        {
            "launch_app" => await HandleLaunchAppAsync(argsJson, cancellationToken),
            "open_uri" => await HandleOpenUriAsync(argsJson, cancellationToken),
            "terminate_process" => HandleTerminateProcess(argsJson),
            _ => CommandResult.Fail($"未知命令：{commandId}", "COMMAND_NOT_FOUND")
        };
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private async Task<CommandResult> HandleLaunchAppAsync(string? argsJson, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        string? entryId = null;
        string? executablePath = null;
        string? arguments = null;
        string? waitForProcessName = null;
        int timeoutMs = 15000;

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var root = doc.RootElement;

            if (root.TryGetProperty("entryId", out var entryProp) && entryProp.ValueKind == JsonValueKind.String)
            {
                entryId = entryProp.GetString();
            }

            if (root.TryGetProperty("executablePath", out var exeProp) && exeProp.ValueKind == JsonValueKind.String)
            {
                executablePath = exeProp.GetString();
            }

            if (root.TryGetProperty("arguments", out var argProp) && argProp.ValueKind == JsonValueKind.String)
            {
                arguments = argProp.GetString();
            }

            if (root.TryGetProperty("waitForProcessName", out var waitProp) && waitProp.ValueKind == JsonValueKind.String)
            {
                waitForProcessName = waitProp.GetString();
            }

            if (root.TryGetProperty("timeoutMs", out var timeoutProp) && timeoutProp.TryGetInt32(out var t))
            {
                timeoutMs = t;
            }
        }
        catch (JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            return CommandResult.Fail("不支持直接通过 executablePath 启动，请使用白名单 entryId。", "INVALID_ARGUMENTS");
        }

        if (string.IsNullOrWhiteSpace(entryId))
        {
            return CommandResult.Fail("缺少 entryId 参数。", "INVALID_ARGUMENTS");
        }

        var matchedEntry = _config.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.OrdinalIgnoreCase));
        if (matchedEntry == null)
        {
            return CommandResult.Fail($"启动项配置中未找到条目 '{entryId}'。", "ENTRY_NOT_FOUND");
        }

        var targetExecutable = matchedEntry.ExecutablePath;
        var targetArguments = arguments ?? matchedEntry.Arguments;
        var targetWaitProcess = waitForProcessName ?? matchedEntry.ProcessName;
        var targetUri = matchedEntry.Uri;
        ProcessLaunchResult launchResult;
        if (!string.IsNullOrWhiteSpace(targetExecutable))
        {
            launchResult = _backend.LaunchExecutable(targetExecutable, targetArguments);
            if (!launchResult.Success && !string.IsNullOrWhiteSpace(targetUri))
            {
                launchResult = _backend.OpenUri(targetUri);
            }
        }
        else if (!string.IsNullOrWhiteSpace(targetUri))
        {
            launchResult = _backend.OpenUri(targetUri);
        }
        else
        {
            return CommandResult.Fail("条目未配置 executablePath 或 uri。", "INVALID_ENTRY");
        }

        if (!launchResult.Success)
        {
            _state.LastResult = launchResult.Error;
            RefreshState();
            return CommandResult.Fail(launchResult.Error ?? "启动可执行程序失败。", "LAUNCH_FAILED");
        }

        if (!string.IsNullOrWhiteSpace(targetWaitProcess))
        {
            var started = await _backend.WaitForProcessAsync(targetWaitProcess, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken);
            if (!started)
            {
                _state.LastResult = $"Timed out waiting for process '{targetWaitProcess}'.";
                RefreshState();
                return CommandResult.Fail($"进程 '{targetWaitProcess}' 在 {timeoutMs} 毫秒内未启动。", "PROCESS_TIMEOUT");
            }
        }

        _state.LastAction = "launch_app";
        _state.LastResult = "Success";
        RefreshState();

        return CommandResult.Ok(new
        {
            success = true,
            processId = launchResult.ProcessId,
            executablePath = targetExecutable
        });
    }

    private async Task<CommandResult> HandleOpenUriAsync(string? argsJson, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        string? uri;
        string? waitForProcessName = null;
        int timeoutMs = 15000;

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var root = doc.RootElement;

            if (!root.TryGetProperty("uri", out var uriProp) || uriProp.ValueKind != JsonValueKind.String)
            {
                return CommandResult.Fail("缺少 uri 参数。", "INVALID_ARGUMENTS");
            }

            uri = uriProp.GetString();
            if (string.IsNullOrWhiteSpace(uri))
            {
                return CommandResult.Fail("uri 不能为空。", "INVALID_ARGUMENTS");
            }

            if (root.TryGetProperty("waitForProcessName", out var waitProp) && waitProp.ValueKind == JsonValueKind.String)
            {
                waitForProcessName = waitProp.GetString();
            }

            if (root.TryGetProperty("timeoutMs", out var timeoutProp) && timeoutProp.TryGetInt32(out var t))
            {
                timeoutMs = t;
            }
        }
        catch (JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }

        var colonIdx = uri.IndexOf(':');
        if (colonIdx <= 0)
        {
            return CommandResult.Fail("URI 格式错误。", "INVALID_ARGUMENTS");
        }

        var scheme = uri.Substring(0, colonIdx);
        if (!_backend.ValidateUriHandler(scheme, out _, out var handlerError))
        {
            return CommandResult.Fail(handlerError ?? $"URI 协议 '{scheme}' 没有已注册的有效处理程序。", "URI_HANDLER_NOT_AVAILABLE");
        }

        var openResult = _backend.OpenUri(uri);
        if (!openResult.Success)
        {
            return CommandResult.Fail(openResult.Error ?? "打开 URI 失败。", "OPEN_URI_FAILED");
        }

        if (!string.IsNullOrWhiteSpace(waitForProcessName))
        {
            var started = await _backend.WaitForProcessAsync(waitForProcessName, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken);
            if (!started)
            {
                return CommandResult.Fail($"进程 '{waitForProcessName}' 在 {timeoutMs} 毫秒内未启动。", "PROCESS_TIMEOUT");
            }
        }

        _state.LastAction = "open_uri";
        _state.LastResult = "Success";
        RefreshState();

        return CommandResult.Ok(new
        {
            success = true,
            uri
        });
    }

    private CommandResult HandleTerminateProcess(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return CommandResult.Fail("缺少参数 JSON。", "INVALID_ARGUMENTS");
        }

        string? processName;
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("processName", out var procProp) || procProp.ValueKind != JsonValueKind.String)
            {
                return CommandResult.Fail("缺少 processName 参数。", "INVALID_ARGUMENTS");
            }
            processName = procProp.GetString();
            if (string.IsNullOrWhiteSpace(processName))
            {
                return CommandResult.Fail("processName 不能为空。", "INVALID_ARGUMENTS");
            }
        }
        catch (JsonException)
        {
            return CommandResult.Fail("JSON 负载格式无效。", "INVALID_ARGUMENTS");
        }

        var count = _backend.TerminateProcessByName(processName);
        _state.LastAction = "terminate_process";
        _state.LastResult = $"Terminated {count} instance(s) of '{processName}'.";
        RefreshState();

        return CommandResult.Ok(new
        {
            processName,
            terminatedCount = count
        });
    }

    private void RefreshState()
    {
        _state.Entries = _config.Entries.Select(e => new AppEntryStatusDto
        {
            Id = e.Id,
            Name = e.Name,
            ProcessName = e.ProcessName,
            IsRunning = !string.IsNullOrWhiteSpace(e.ProcessName) && _backend.IsProcessRunning(e.ProcessName)
        }).ToList();

        if (string.IsNullOrWhiteSpace(_state.SelectedEntryId) ||
            !_config.Entries.Any(e => string.Equals(e.Id, _state.SelectedEntryId, StringComparison.OrdinalIgnoreCase)))
        {
            _state.SelectedEntryId = _config.Entries.FirstOrDefault()?.Id;
        }

        _hostContext?.PublishState(_state);
    }
}
