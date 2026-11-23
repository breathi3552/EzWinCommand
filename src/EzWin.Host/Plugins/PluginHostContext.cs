using EzWin.Host.Resources;
using EzWin.Host.State;
using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Plugins;

public class PluginHostContext : IPluginHostContext
{
    private readonly string _pluginId;
    private readonly PluginManager _pluginManager;
    private readonly IStateHub _stateHub;
    private readonly IResourceStore _resourceStore;
    private readonly ILogger _logger;

    public PluginHostContext(
        string pluginId,
        PluginManager pluginManager,
        IStateHub stateHub,
        IResourceStore resourceStore,
        ILoggerFactory loggerFactory)
    {
        _pluginId = pluginId;
        _pluginManager = pluginManager;
        _stateHub = stateHub;
        _resourceStore = resourceStore;
        _logger = loggerFactory.CreateLogger($"Plugin.{pluginId}");
    }

    public ILogger Logger => _logger;

    public event Action<string, System.Text.Json.JsonElement>? PeerStateChanged;

    internal void NotifyPeerStateChanged(string sourcePluginId, System.Text.Json.JsonElement state)
    {
        try
        {
            PeerStateChanged?.Invoke(sourcePluginId, state);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error invoking PeerStateChanged handler for plugin '{PluginId}' from source '{SourcePluginId}'", _pluginId, sourcePluginId);
        }
    }

    public void PublishState(object state)
    {
        _stateHub.PublishState(_pluginId, state);
        _pluginManager.BroadcastPeerStateChanged(_pluginId, state);
    }

    public string? GetConfigJson()
    {
        return _pluginManager.GetPluginConfigJson(_pluginId);
    }

    public Task SaveConfigAsync(System.Text.Json.JsonElement config, CancellationToken cancellationToken = default)
    {
        return _pluginManager.SavePluginConfigFromPluginAsync(_pluginId, config, cancellationToken);
    }

    public System.Text.Json.JsonElement? GetPeerPluginState(string pluginId)
    {
        return _pluginManager.GetPeerPluginState(pluginId);
    }

    public void NotifyCatalogChanged()
    {
        _pluginManager.NotifyPluginCatalogChanged(_pluginId);
    }

    public void ReportFault(string message, Exception? exception = null)
    {
        _logger.LogError(exception, "Fault reported by plugin '{PluginId}': {Message}", _pluginId, message);
    }

    public string RegisterResource(byte[] content, string contentType)
    {
        return _resourceStore.Register(content, contentType);
    }

    public Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        return _pluginManager.InvokeCommandAsync(targetPluginId, commandId, argsJson, cancellationToken);
    }
}
