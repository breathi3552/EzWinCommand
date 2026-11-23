using System.Text.Json;
using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Plugins.Tests.Fakes;

public class TestPluginHostContext : IPluginHostContext
{
    private readonly Dictionary<string, string> _resources = new();
    private readonly Dictionary<string, JsonElement> _peerStates = new(StringComparer.OrdinalIgnoreCase);
    private string? _configJson;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public List<object> PublishedStates { get; } = new();
    public List<JsonElement> PublishedStateElements { get; } = new();
    public List<string> ReportedFaults { get; } = new();
    public int CatalogChangedCount { get; private set; }
    public JsonElement? SavedConfig { get; private set; }

    public event Action<string, JsonElement>? PeerStateChanged;

    public Func<string, string, string?, Task<CommandResult>>? CommandInvoker { get; set; }
    public List<(string TargetPluginId, string CommandId, string? ArgsJson)> InvokedCommands { get; } = new();

    public TestPluginHostContext(string? initialConfigJson = null)
    {
        _configJson = initialConfigJson;
    }

    public void PublishState(object state)
    {
        PublishedStates.Add(state);
        var json = JsonSerializer.Serialize(state);
        using var doc = JsonDocument.Parse(json);
        PublishedStateElements.Add(doc.RootElement.Clone());
    }

    public string? GetConfigJson() => _configJson;

    public Task SaveConfigAsync(JsonElement config, CancellationToken cancellationToken = default)
    {
        SavedConfig = config.Clone();
        _configJson = config.GetRawText();
        return Task.CompletedTask;
    }

    public void SetPeerPluginState(string pluginId, JsonElement state)
    {
        _peerStates[pluginId] = state;
        PeerStateChanged?.Invoke(pluginId, state);
    }

    public JsonElement? GetPeerPluginState(string pluginId)
    {
        return _peerStates.TryGetValue(pluginId, out var state) ? state : null;
    }

    public void NotifyCatalogChanged()
    {
        CatalogChangedCount++;
    }

    public void ReportFault(string message, Exception? exception = null)
    {
        ReportedFaults.Add(message);
    }

    public string RegisterResource(byte[] content, string contentType)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(content)).ToLowerInvariant();
        _resources[hash] = contentType;
        return hash;
    }

    public async Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        InvokedCommands.Add((targetPluginId, commandId, argsJson));
        if (CommandInvoker != null)
        {
            return await CommandInvoker(targetPluginId, commandId, argsJson);
        }
        return CommandResult.Ok();
    }
}
