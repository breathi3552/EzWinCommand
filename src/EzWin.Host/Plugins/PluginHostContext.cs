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

    public void PublishState(object state)
    {
        _stateHub.PublishState(_pluginId, state);
    }

    public string? GetConfigJson()
    {
        return _pluginManager.GetPluginConfigJson(_pluginId);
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
