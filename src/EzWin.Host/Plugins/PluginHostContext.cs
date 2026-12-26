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
    private readonly object _stateLock = new();
    private enum Phase { Starting, Active, Stopped }
    private volatile Phase _phase = Phase.Active;
    private object? _initialState;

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

    internal PluginHostContext(
        string pluginId,
        PluginManager pluginManager,
        IStateHub stateHub,
        IResourceStore resourceStore,
        ILoggerFactory loggerFactory,
        bool initializing)
        : this(pluginId, pluginManager, stateHub, resourceStore, loggerFactory)
    {
        if (initializing) _phase = Phase.Starting;
    }

    internal void Activate()
    {
        object? initialState;
        lock (_stateLock)
        {
            initialState = _initialState;
            _initialState = null;
            if (initialState != null)
            {
                _stateHub.PublishState(_pluginId, initialState);
            }
            _phase = Phase.Active;
        }
        if (initialState != null)
        {
            _pluginManager.BroadcastPeerStateChanged(_pluginId, initialState);
        }
    }

    internal void Deactivate()
    {
        lock (_stateLock)
        {
            _phase = Phase.Stopped;
            _initialState = null;
            PeerStateChanged = null;
        }
    }

    public ILogger Logger => _logger;

    public event Action<string, System.Text.Json.JsonElement>? PeerStateChanged;

    internal void NotifyPeerStateChanged(string sourcePluginId, System.Text.Json.JsonElement state)
    {
        if (_phase != Phase.Active) return;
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
        ArgumentNullException.ThrowIfNull(state);
        lock (_stateLock)
        {
            if (_phase == Phase.Stopped) return;
            if (_phase == Phase.Starting)
            {
                _initialState = state;
                return;
            }
            _stateHub.PublishState(_pluginId, state);
        }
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
        if (_phase == Phase.Active)
        {
            _pluginManager.NotifyPluginCatalogChanged(_pluginId);
        }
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
