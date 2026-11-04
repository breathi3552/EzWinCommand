using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Plugins.Tests.Fakes;

public class TestPluginHostContext : IPluginHostContext
{
    public ILogger Logger { get; } = NullLogger.Instance;
    public List<object> PublishedStates { get; } = new();
    public List<string> ReportedFaults { get; } = new();

    public void PublishState(object state)
    {
        PublishedStates.Add(state);
    }

    public string? GetConfigJson() => null;

    public void ReportFault(string message, Exception? exception = null)
    {
        ReportedFaults.Add(message);
    }

    public string RegisterResource(byte[] content, string contentType) => "dummy-resource-id";

    public Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(CommandResult.Ok());
    }
}
