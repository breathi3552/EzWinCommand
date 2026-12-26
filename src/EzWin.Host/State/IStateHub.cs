using EzWin.Protocol;
using Microsoft.AspNetCore.Http;

namespace EzWin.Host.State;

public interface IStateHub
{
    void PublishState(string pluginId, object state);

    StateSnapshotResponse GetSnapshot();

    void NotifyCatalogChanged(string? pluginId = null);

    object? GetPluginState(string pluginId);

    void RemovePluginState(string pluginId);
    void BroadcastEvent(string eventType, object? data, bool loopbackOnly = false);

    Task SubscribeAsync(HttpResponse response, long? since, string? deviceId, bool isLoopbackManagement, CancellationToken cancellationToken);

    void DisconnectDevice(string deviceId);
}
