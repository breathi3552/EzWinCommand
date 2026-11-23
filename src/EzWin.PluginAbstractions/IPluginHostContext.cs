using Microsoft.Extensions.Logging;

namespace EzWin.PluginAbstractions;

public interface IPluginHostContext
{
    ILogger Logger { get; }

    void PublishState(object state);

    string? GetConfigJson();

    Task SaveConfigAsync(System.Text.Json.JsonElement config, CancellationToken cancellationToken = default);

    System.Text.Json.JsonElement? GetPeerPluginState(string pluginId);
    event Action<string, System.Text.Json.JsonElement>? PeerStateChanged;


    void NotifyCatalogChanged();

    void ReportFault(string message, Exception? exception = null);

    string RegisterResource(byte[] content, string contentType);

    Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default);
}
