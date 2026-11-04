using System.Security.Cryptography;
using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Plugins;

public class PluginHostContext : IPluginHostContext
{
    private readonly string _pluginId;
    private readonly PluginManager _pluginManager;
    private readonly ILogger _logger;

    public PluginHostContext(string pluginId, PluginManager pluginManager, ILoggerFactory loggerFactory)
    {
        _pluginId = pluginId;
        _pluginManager = pluginManager;
        _logger = loggerFactory.CreateLogger($"Plugin.{pluginId}");
    }

    public ILogger Logger => _logger;

    public void PublishState(object state)
    {
        _pluginManager.HandlePluginStatePublished(_pluginId, state);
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
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        _pluginManager.StoreResource(hash, content, contentType);
        return hash;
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
