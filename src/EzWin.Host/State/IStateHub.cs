using EzWin.Protocol;
using Microsoft.AspNetCore.Http;

namespace EzWin.Host.State;

public interface IStateHub
{
    long CurrentRevision { get; }

    void PublishState(string pluginId, object state);

    StateSnapshotResponse GetSnapshot();

    void NotifyCatalogChanged();

    void RemovePluginState(string pluginId);

    Task SubscribeAsync(HttpResponse response, long? since, CancellationToken cancellationToken);
}
