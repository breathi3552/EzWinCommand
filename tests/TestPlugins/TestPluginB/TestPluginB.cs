using System.Text.Json;
using Microsoft.Extensions.Logging;
using EzWin.PluginAbstractions;

namespace TestPluginB;

public class PluginB : IPlugin
{
    private IPluginHostContext? _context;

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "add",
                    Title = "Add Numbers",
                    Description = "Adds two numbers together",
                    ParametersSchema = """
                    {
                      "type": "object",
                      "properties": {
                        "a": { "type": "number" },
                        "b": { "type": "number" }
                      },
                      "required": ["a", "b"]
                    }
                    """,
                    TimeoutSeconds = 5
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _context = hostContext;
        _context.Logger.LogInformation("TestPluginB initialized");
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        if (commandId == "add")
        {
            using var doc = JsonDocument.Parse(argsJson ?? "{}");
            var a = doc.RootElement.GetProperty("a").GetDouble();
            var b = doc.RootElement.GetProperty("b").GetDouble();
            return Task.FromResult(CommandResult.Ok(new { sum = a + b }));
        }

        return Task.FromResult(CommandResult.Fail($"Unknown command '{commandId}'", "UNKNOWN_COMMAND"));
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _context?.Logger.LogInformation("TestPluginB stopped");
        return Task.CompletedTask;
    }
}
