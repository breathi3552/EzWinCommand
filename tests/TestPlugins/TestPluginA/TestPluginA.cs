using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace TestPluginA;

public sealed class PluginA : IPlugin
{
    private IPluginHostContext _host = null!;

    public PluginDescriptor Describe() => new()
    {
        ConfigSchema = """
            {"type":"object","required":["intervalSeconds"],"properties":{
                "intervalSeconds":{"type":"integer","minimum":1,"maximum":60}
            },"additionalProperties":false}
            """,
        Commands =
        [
            new() { Id = "echo", Title = "Echo", AllowConcurrent = true, ParametersSchema = """
                {"type":"object","required":["message"],"properties":{
                    "message":{"type":"string","minLength":1},
                    "count":{"type":"integer","minimum":1,"maximum":4}
                },"additionalProperties":false}
                """ },
            new() { Id = "publish", Title = "Publish state" },
            new() { Id = "burst", Title = "Publish 256 changes" },
            new() { Id = "hold", Title = "Hold until released" },
            new() { Id = "timeout", Title = "Hold past the host deadline", AllowConcurrent = true, TimeoutSeconds = 1 },
            new() { Id = "add_from_b", Title = "Add through plugin B" },
            new() { Id = "resource", Title = "Publish an image resource" }
        ],
        Ui = new UiDescriptor
        {
            Root = new SectionNode
            {
                Title = "Echo controls",
                Children =
                [
                    new TextNode { Value = "$state.status" },
                    new InputNode { Field = "message", InputType = "text", Placeholder = "Message" },
                    new ButtonNode { Label = "Echo twice", Command = "echo", Args = new JsonObject { ["count"] = 2 } }
                ]
            }
        }
    };

    public Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken)
    {
        _host = hostContext;
        _host.PublishState(new JsonObject { ["status"] = "ready" });
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(configJson);
        using var saved = JsonDocument.Parse(_host.GetConfigJson() ?? "{}");
        if (document.RootElement.TryGetProperty("intervalSeconds", out var interval))
        {
            var seconds = interval.GetInt32();
            if (saved.RootElement.GetProperty("intervalSeconds").GetInt32() != seconds)
                throw new InvalidOperationException("The saved interval does not match the live configuration.");
            if (seconds == 13) throw new InvalidOperationException("This interval cannot be applied live.");
            _host.PublishState(new JsonObject { ["intervalSeconds"] = seconds });
        }
        return Task.CompletedTask;
    }

    public async Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(string.IsNullOrEmpty(argsJson) ? "{}" : argsJson);
        var args = document.RootElement;
        switch (commandId)
        {
            case "echo":
                var message = args.GetProperty("message").GetString();
                var count = args.TryGetProperty("count", out var value) ? value.GetInt32() : 1;
                return CommandResult.Ok(new JsonObject { ["reply"] = string.Concat(Enumerable.Repeat(message, count)) });
            case "publish":
                _host.PublishState(args);
                return CommandResult.Ok();
            case "burst":
                for (var step = 1; step <= 256; step++) _host.PublishState(new JsonObject { ["step"] = step });
                return CommandResult.Ok();
            case "hold":
            case "timeout":
                var waitToken = commandId == "hold" ? cancellationToken : CancellationToken.None;
                await using (var pipe = new NamedPipeClientStream(".", args.GetProperty("pipe").GetString()!,
                    PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    await pipe.ConnectAsync(waitToken);
                    await pipe.WriteAsync(new byte[] { 1 }, waitToken);
                    var release = new byte[1];
                    if (await pipe.ReadAsync(release, waitToken) != 1)
                        return CommandResult.Fail("Release signal missing");
                }
                _host.PublishState(new JsonObject { ["status"] = "completed" });
                return CommandResult.Ok();
            case "add_from_b":
                return await _host.InvokeCommandAsync("sample.plugin-b", "add", argsJson, cancellationToken);
            case "resource":
                return CommandResult.Ok(new JsonObject { ["resourceId"] = _host.RegisterResource(
                    Convert.FromBase64String(args.GetProperty("bytes").GetString()!), "image/png") });
            default:
                return CommandResult.Fail("Unknown sample command", "UNKNOWN_COMMAND");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
