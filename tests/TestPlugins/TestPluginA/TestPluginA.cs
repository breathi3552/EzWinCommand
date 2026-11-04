using System.Text.Json;
using Microsoft.Extensions.Logging;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace TestPluginA;

public class PluginA : IPlugin
{
    private IPluginHostContext? _context;
    public static bool LongRunningCompleted { get; set; }
    public static int ExecutionCount { get; set; }

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            ConfigSchema = """
            {
              "type": "object",
              "properties": {
                "serverUrl": { "type": "string" },
                "intervalSeconds": { "type": "integer", "minimum": 1 }
              },
              "required": ["serverUrl"]
            }
            """,
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "get_config",
                    Title = "Get Host Config",
                    Description = "Returns the config from IPluginHostContext",
                    TimeoutSeconds = 5
                },
                new()
                {
                    Id = "echo",
                    Title = "Echo Message",
                    Description = "Echoes the input message",
                    ParametersSchema = """
                    {
                      "type": "object",
                      "properties": {
                        "message": { "type": "string" },
                        "count": { "type": "integer", "minimum": 1 }
                      },
                      "required": ["message"]
                    }
                    """,
                    TimeoutSeconds = 5
                },
                new()
                {
                    Id = "long_running",
                    Title = "Long Running Task",
                    Description = "Simulates a long running task that takes 300ms",
                    TimeoutSeconds = 10
                },
                new()
                {
                    Id = "call_plugin_b",
                    Title = "Call Plugin B",
                    Description = "Cross-plugin call to test.plugin-b add command",
                    TimeoutSeconds = 5
                },
                new()
                {
                    Id = "timeout_test",
                    Title = "Timeout Test",
                    Description = "Command that times out",
                    TimeoutSeconds = 1
                },
                new()
                {
                    Id = "publish_state",
                    Title = "Publish State",
                    Description = "Publishes new state to the host",
                    TimeoutSeconds = 5
                },
                new()
                {
                    Id = "register_resource",
                    Title = "Register Resource",
                    Description = "Registers a binary resource with the host",
                    TimeoutSeconds = 5
                }
            },
            Ui = new UiDescriptor
            {
                Root = new SectionNode
                {
                    Title = "Test Controls",
                    Collapsible = true,
                    Children = new List<UiNode>
                    {
                        new RowNode
                        {
                            Justify = "space-between",
                            Gap = "md",
                            Children = new List<UiNode>
                            {
                                new ImageNode { Icon = "rocket", Size = "sm" },
                                new ColumnNode
                                {
                                    Children = new List<UiNode>
                                    {
                                        new TextNode { Value = "Echo Card", Variant = "title" },
                                        new TextNode { Value = "Subtitle info", Variant = "caption" }
                                    }
                                }
                            }
                        },
                        new ProgressNode { Value = 50.0, Max = 100.0, Label = "Progress" },
                        new InputNode { Field = "message", InputType = "text", Placeholder = "Enter message" },
                        new SwitchNode { Field = "active", Label = "Active Switch", Value = true, Command = "toggle" },
                        new SelectNode
                        {
                            Field = "mode",
                            Label = "Mode",
                            Options = new List<SelectOption>
                            {
                                new() { Label = "Fast", Value = "fast" },
                                new() { Label = "Slow", Value = "slow" }
                            }
                        },
                        new SliderNode { Field = "volume", Label = "Volume", Min = 0, Max = 100, Step = 1, Value = 80 },
                        new ButtonNode { Label = "Execute Echo", Command = "echo", Variant = "primary" }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _context = hostContext;
        _context.Logger.LogInformation("TestPluginA initialized");
        _context.PublishState(new Dictionary<string, object>
        {
            ["status"] = "ready",
            ["initialCount"] = 0
        });
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        ExecutionCount++;
        switch (commandId)
        {
            case "get_config":
                return CommandResult.Ok(new { config = _context?.GetConfigJson() });

            case "echo":
                using (var doc = JsonDocument.Parse(argsJson ?? "{}"))
                {
                    var msg = doc.RootElement.GetProperty("message").GetString();
                    var count = doc.RootElement.TryGetProperty("count", out var countProp) ? countProp.GetInt32() : 1;
                    return CommandResult.Ok(new { reply = string.Concat(Enumerable.Repeat(msg, count)) });
                }

            case "long_running":
                LongRunningCompleted = false;
                string? completionFile = null;
                if (!string.IsNullOrWhiteSpace(argsJson))
                {
                    using var doc = JsonDocument.Parse(argsJson);
                    if (doc.RootElement.TryGetProperty("completionFile", out var fileProp))
                    {
                        completionFile = fileProp.GetString();
                    }
                }
                await Task.Delay(400, cancellationToken);
                LongRunningCompleted = true;
                if (!string.IsNullOrEmpty(completionFile))
                {
                    File.WriteAllText(completionFile, "done");
                }
                return CommandResult.Ok(new { status = "done" });

            case "call_plugin_b":
                if (_context == null) return CommandResult.Fail("Context is null");
                var result = await _context.InvokeCommandAsync(
                    "test.plugin-b",
                    "add",
                    argsJson ?? """{"a": 10, "b": 20}""",
                    cancellationToken);
                return result;

            case "timeout_test":
                await Task.Delay(3000, cancellationToken);
                return CommandResult.Ok("Finished after delay");

            case "publish_state":
                if (_context == null) return CommandResult.Fail("Context is null");
                var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson ?? "{}");
                _context.PublishState(dict ?? new Dictionary<string, object>());
                return CommandResult.Ok();

            case "register_resource":
                if (_context == null) return CommandResult.Fail("Context is null");
                using (var doc = JsonDocument.Parse(argsJson ?? "{}"))
                {
                    var contentStr = doc.RootElement.GetProperty("content").GetString() ?? "";
                    var contentType = doc.RootElement.TryGetProperty("contentType", out var ct) ? ct.GetString()! : "text/plain";
                    var bytes = System.Text.Encoding.UTF8.GetBytes(contentStr);
                    var hash = _context.RegisterResource(bytes, contentType);
                    return CommandResult.Ok(new { hash });
                }

            default:
                return CommandResult.Fail($"Unknown command '{commandId}'", "UNKNOWN_COMMAND");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _context?.Logger.LogInformation("TestPluginA stopped");
        return Task.CompletedTask;
    }
}
