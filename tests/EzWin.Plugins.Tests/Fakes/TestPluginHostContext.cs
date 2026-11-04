using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Plugins.Tests.Fakes;

public class TestPluginHostContext : IPluginHostContext
{
    public ILogger Logger { get; } = NullLogger.Instance;
    public List<object> PublishedStates { get; } = new();
    public List<string> ReportedFaults { get; } = new();
    public List<(byte[] Bytes, string ContentType, string Hash)> RegisteredResources { get; } = new();
    public List<(string PluginId, string CommandId, string? ArgsJson)> InvocationHistory { get; } = new();
    public Func<string, string, string?, Task<CommandResult>>? InvokeHandler { get; set; }

    public void PublishState(object state)
    {
        PublishedStates.Add(state);
    }

    public string? GetConfigJson() => null;

    public void ReportFault(string message, Exception? exception = null)
    {
        ReportedFaults.Add(message);
    }

    public string RegisterResource(byte[] content, string contentType)
    {
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(sha256.ComputeHash(content)).ToLowerInvariant();
        RegisteredResources.Add((content, contentType, hash));
        return hash;
    }

    public Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        InvocationHistory.Add((targetPluginId, commandId, argsJson));
        if (InvokeHandler != null)
        {
            return InvokeHandler(targetPluginId, commandId, argsJson);
        }
        return Task.FromResult(CommandResult.Ok());
    }
}
