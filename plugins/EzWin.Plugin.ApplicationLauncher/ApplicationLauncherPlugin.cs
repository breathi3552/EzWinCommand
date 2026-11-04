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
    public List<AppEntryConfig> Entries { get; set; } = new();
}

public class AppEntryConfig
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("executablePath")]
    public string ExecutablePath { get; set; } = string.Empty;

    [JsonPropertyName("arguments")]
    public string? Arguments { get; set; }

    [JsonPropertyName("processName")]
    public string? ProcessName { get; set; }
}

public class AppLauncherPluginState
{
    [JsonPropertyName("entries")]
    public List<AppEntryStatusDto> Entries { get; set; } = new();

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
            : new List<AppEntryConfig>
            {
                new() { Id = "steam", Name = "Steam", ProcessName = "steam" }
            };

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
                                "arguments": { "type": "string" },
                                "processName": { "type": "string" }
                            },
                            "required": ["id", "name", "executablePath"]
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
                    Description = "根据白名单条目或指定可执行文件路径启动应用",
                    ParametersSchema = """
                    {
                        "type": "object",
                        "properties": {
                            "entryId": { "type": "string" },
                            "executablePath": { "type": "string" },
                            "arguments": { "type": "string" },
                            "waitForProcessName": { "type": "string" },
                            "timeoutMs": { "type": "integer" }
                        }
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
                    Children = actionRows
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
                var parsed = JsonSerializer.Deserialize<AppLauncherConfig>(configJson);
                if (parsed != null) _config = parsed;
            }
            catch
            {
                // Ignore invalid initial config
            }
        }

        RefreshState();
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(configJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<AppLauncherConfig>(configJson);
                if (parsed != null)
                {
                    _config = parsed;
                    RefreshState();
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
            "launch_app" => await HandleLaunchAppAsync(argsJson, cancellationToken),
            "open_uri" => await HandleOpenUriAsync(argsJson, cancellationToken),
            "terminate_process" => HandleTerminateProcess(argsJson),
            _ => CommandResult.Fail($"Unknown command: {commandId}", "COMMAND_NOT_FOUND")
        };
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private async Task<CommandResult> HandleLaunchAppAsync(string? argsJson, CancellationToken cancellationToken)
    {
        string? entryId = null;
        string? executablePath = null;
        string? arguments = null;
        string? waitForProcessName = null;
        int timeoutMs = 15000;

        if (!string.IsNullOrWhiteSpace(argsJson))
        {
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
                return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
            }
        }

        string targetExecutable;
        string? targetArguments = arguments;
        string? targetWaitProcess = waitForProcessName;

        if (!string.IsNullOrWhiteSpace(entryId))
        {
            var matchedEntry = _config.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.OrdinalIgnoreCase));
            if (matchedEntry == null)
            {
                return CommandResult.Fail($"Entry '{entryId}' not found in launcher configuration.", "ENTRY_NOT_FOUND");
            }

            targetExecutable = matchedEntry.ExecutablePath;
            targetArguments = arguments ?? matchedEntry.Arguments;
            targetWaitProcess = waitForProcessName ?? matchedEntry.ProcessName;
        }
        else if (!string.IsNullOrWhiteSpace(executablePath))
        {
            targetExecutable = executablePath;
        }
        else
        {
            return CommandResult.Fail("Either entryId or executablePath must be provided.", "INVALID_ARGUMENTS");
        }

        var launchResult = _backend.LaunchExecutable(targetExecutable, targetArguments);
        if (!launchResult.Success)
        {
            _state.LastResult = launchResult.Error;
            RefreshState();
            return CommandResult.Fail(launchResult.Error ?? "Failed to launch executable.", "LAUNCH_FAILED");
        }

        if (!string.IsNullOrWhiteSpace(targetWaitProcess))
        {
            var started = await _backend.WaitForProcessAsync(targetWaitProcess, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken);
            if (!started)
            {
                _state.LastResult = $"Timed out waiting for process '{targetWaitProcess}'.";
                RefreshState();
                return CommandResult.Fail($"Process '{targetWaitProcess}' did not start within {timeoutMs}ms.", "PROCESS_TIMEOUT");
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
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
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
                return CommandResult.Fail("uri is required.", "INVALID_ARGUMENTS");
            }

            uri = uriProp.GetString();
            if (string.IsNullOrWhiteSpace(uri))
            {
                return CommandResult.Fail("uri cannot be empty.", "INVALID_ARGUMENTS");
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
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
        }

        var colonIdx = uri.IndexOf(':');
        if (colonIdx <= 0)
        {
            return CommandResult.Fail("Malformed URI.", "INVALID_ARGUMENTS");
        }

        var scheme = uri.Substring(0, colonIdx);
        if (!_backend.ValidateUriHandler(scheme, out _))
        {
            return CommandResult.Fail($"URI scheme '{scheme}' does not have a registered valid handler.", "URI_HANDLER_NOT_AVAILABLE");
        }

        var openResult = _backend.OpenUri(uri);
        if (!openResult.Success)
        {
            return CommandResult.Fail(openResult.Error ?? "Failed to open URI.", "OPEN_URI_FAILED");
        }

        if (!string.IsNullOrWhiteSpace(waitForProcessName))
        {
            var started = await _backend.WaitForProcessAsync(waitForProcessName, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken);
            if (!started)
            {
                return CommandResult.Fail($"Process '{waitForProcessName}' did not start within {timeoutMs}ms.", "PROCESS_TIMEOUT");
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
            return CommandResult.Fail("Arguments JSON is required.", "INVALID_ARGUMENTS");
        }

        string? processName;
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("processName", out var procProp) || procProp.ValueKind != JsonValueKind.String)
            {
                return CommandResult.Fail("processName is required.", "INVALID_ARGUMENTS");
            }
            processName = procProp.GetString();
            if (string.IsNullOrWhiteSpace(processName))
            {
                return CommandResult.Fail("processName cannot be empty.", "INVALID_ARGUMENTS");
            }
        }
        catch (JsonException)
        {
            return CommandResult.Fail("Invalid JSON payload.", "INVALID_ARGUMENTS");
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

        _hostContext?.PublishState(_state);
    }
}
