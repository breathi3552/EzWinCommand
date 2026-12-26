using System.Text.Json;
using EzWin.PluginAbstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Plugins.Tests.Fakes;

internal sealed class TestPluginHostContext(string? configJson = null) : IPluginHostContext
{
    private readonly Dictionary<string, (IPlugin Plugin, TestPluginHostContext Host)> _peers = new();
    private event Action<JsonElement>? StatePublished;

    public ILogger Logger => NullLogger.Instance;
    public JsonElement State { get; private set; }
    public int PublicationCount { get; private set; }
    public JsonElement? SavedConfig { get; private set; }
    public List<(string Reference, byte[] Bytes, string ContentType)> Resources { get; } = [];
    public event Action<string, JsonElement>? PeerStateChanged;

    public void PublishState(object state)
    {
        State = JsonSerializer.SerializeToElement(state);
        PublicationCount++;
        StatePublished?.Invoke(State);
    }

    public string? GetConfigJson() => configJson;

    public Task SaveConfigAsync(JsonElement config, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        configJson = config.GetRawText();
        SavedConfig = config;
        return Task.CompletedTask;
    }

    public void Attach(string pluginId, IPlugin plugin, TestPluginHostContext host)
    {
        _peers.Add(pluginId, (plugin, host));
        host.StatePublished += state => PeerStateChanged?.Invoke(pluginId, state);
    }

    public JsonElement? GetPeerPluginState(string pluginId) =>
        _peers.TryGetValue(pluginId, out var peer) ? peer.Host.State : null;

    public Task<CommandResult> InvokeCommandAsync(string targetPluginId, string commandId, string? argsJson,
        CancellationToken cancellationToken = default) => _peers[targetPluginId].Plugin.ExecuteAsync(commandId, argsJson, cancellationToken);

    public string RegisterResource(byte[] content, string contentType)
    {
        var reference = $"cover-{Resources.Count + 1}";
        Resources.Add((reference, content, contentType));
        return reference;
    }

    public void NotifyCatalogChanged() { }
    public void ReportFault(string message, Exception? exception = null) { }
}
