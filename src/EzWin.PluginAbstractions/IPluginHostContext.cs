using Microsoft.Extensions.Logging;

namespace EzWin.PluginAbstractions;

public interface IPluginHostContext
{
    ILogger Logger { get; }

    void PublishState(object state);

    string? GetConfigJson();

    void ReportFault(string message, Exception? exception = null);

    string RegisterResource(byte[] content, string contentType);

    Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default);
}
