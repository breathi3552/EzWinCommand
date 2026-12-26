using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.PluginAbstractions;

namespace TestPluginB;

public sealed class PluginB : IPlugin
{
    public PluginDescriptor Describe() => new()
    {
        Commands =
        [
            new() { Id = "add", Title = "Add", ParametersSchema = """
                {"type":"object","required":["a","b"],"properties":{
                    "a":{"type":"number"},"b":{"type":"number"}
                }}
                """ }
        ]
    };

    public Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        if (commandId != "add") return Task.FromResult(CommandResult.Fail("Unknown sample command"));
        using var document = JsonDocument.Parse(argsJson!);
        var args = document.RootElement;
        return Task.FromResult(CommandResult.Ok(new JsonObject
        {
            ["sum"] = args.GetProperty("a").GetDouble() + args.GetProperty("b").GetDouble()
        }));
    }

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
