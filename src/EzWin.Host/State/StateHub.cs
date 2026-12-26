using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using EzWin.Protocol;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.State;

public class StateHub : IStateHub
{
    private readonly ILogger<StateHub> _logger;
    private readonly TimeSpan _heartbeatInterval;

    private readonly object _stateLock = new();
    private long _revision;
    private readonly Dictionary<string, object> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(long Revision, SseMessage Message)> _replayBuffer = new();
    private const int MaxReplaySize = 128;
    private const int SubscriberCapacity = MaxReplaySize + 16;
    private static readonly JsonSerializerOptions StateJsonOptions = new(JsonSerializerDefaults.Web);

    public record SubscriberRegistration(Channel<SseMessage> Channel, string? DeviceId, bool IsLoopbackManagement);
    private readonly Dictionary<SubscriberRegistration, CancellationTokenSource> _subscribers = new();

    public record SseMessage(string Event, object? Data, string? Id = null);

    public StateHub(IOptions<StateHubOptions> options, ILogger<StateHub> logger)
    {
        _heartbeatInterval = options.Value.HeartbeatInterval;
        _logger = logger;
    }

    public void PublishState(string pluginId, object state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(state);

        object frozenState = state is JsonElement element ? element.Clone() : JsonSerializer.SerializeToElement(state, StateJsonOptions);
        long revision;

        lock (_stateLock)
        {
            revision = ++_revision;
            _states[pluginId] = frozenState;

            var stateEvent = new StateChangedEvent
            {
                Revision = revision,
                PluginId = pluginId,
                State = frozenState
            };

            var message = new SseMessage("state_changed", stateEvent, FormatRevision(revision));
            if (_replayBuffer.Count == MaxReplaySize)
            {
                _replayBuffer.Dequeue();
            }
            _replayBuffer.Enqueue((revision, message));
            BroadcastLocked(message);
        }

        _logger.LogDebug("Plugin '{PluginId}' state updated at revision {Revision}", pluginId, revision);
    }

    public StateSnapshotResponse GetSnapshot()
    {
        lock (_stateLock)
        {
            return GetSnapshotLocked();
        }
    }

    private StateSnapshotResponse GetSnapshotLocked() => new()
    {
        Revision = _revision,
        States = new Dictionary<string, object>(_states, StringComparer.OrdinalIgnoreCase)
    };

    private SseMessage CreateSnapshotMessageLocked() =>
        new("state.snapshot", GetSnapshotLocked(), FormatRevision(_revision));

    private static string FormatRevision(long revision) => revision.ToString(CultureInfo.InvariantCulture);

    public void NotifyCatalogChanged(string? pluginId = null)
    {
        _logger.LogDebug("Broadcasting catalog_changed notification (plugin: {PluginId})", pluginId);
        var evt = new CatalogChangedEvent { PluginId = pluginId };
        lock (_stateLock)
        {
            BroadcastLocked(new SseMessage("catalog_changed", evt));
            BroadcastLocked(new SseMessage("plugin.catalog_changed", evt));
        }
    }

    public object? GetPluginState(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId)) return null;
        lock (_stateLock)
        {
            return _states.TryGetValue(pluginId, out var state) ? state : null;
        }
    }

    public void RemovePluginState(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        lock (_stateLock)
        {
            if (_states.Remove(pluginId))
            {
                _revision++;
                // A client cannot apply older deltas across a state deletion.
                _replayBuffer.Clear();
                if (_subscribers.Count > 0)
                {
                    BroadcastLocked(CreateSnapshotMessageLocked());
                }
            }
        }
    }

    public void DisconnectDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;

        lock (_stateLock)
        {
            foreach (var (subscriber, disconnectCts) in _subscribers)
            {
                if (string.Equals(subscriber.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    _ = disconnectCts.CancelAsync();
                }
            }
        }
    }

    public async Task SubscribeAsync(HttpResponse response, long? since, string? deviceId, bool isLoopbackManagement, CancellationToken cancellationToken)
    {
        using var disconnectCts = new CancellationTokenSource();
        using var effectiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, disconnectCts.Token);
        var effectiveToken = effectiveCts.Token;

        var channel = Channel.CreateBounded<SseMessage>(new BoundedChannelOptions(SubscriberCapacity)
        {
            SingleReader = true,
            SingleWriter = false
        });

        var subReg = new SubscriberRegistration(channel, deviceId, isLoopbackManagement);
        lock (_stateLock)
        {
            // Register and replay under the same lock used to publish so no revision can slip
            // in between or overtake the queued history.
            if (since is { } cursor && cursor != _revision)
            {
                if (cursor < _revision - _replayBuffer.Count || cursor > _revision)
                {
                    channel.Writer.TryWrite(CreateSnapshotMessageLocked());
                }
                else
                {
                    foreach (var (revision, message) in _replayBuffer)
                    {
                        if (revision > cursor)
                        {
                            channel.Writer.TryWrite(message);
                        }
                    }
                }
            }
            _subscribers.Add(subReg, disconnectCts);
        }

        try
        {
            await response.Body.FlushAsync(effectiveToken);

            while (!effectiveToken.IsCancellationRequested)
            {
                using var timeoutCts = new CancellationTokenSource(_heartbeatInterval);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(effectiveToken, timeoutCts.Token);

                try
                {
                    var hasItem = await channel.Reader.WaitToReadAsync(linkedCts.Token);
                    if (!hasItem) break;

                    while (channel.Reader.TryRead(out var msg))
                    {
                        disconnectCts.Token.ThrowIfCancellationRequested();
                        effectiveToken.ThrowIfCancellationRequested();
                        await WriteSseMessageAsync(response, msg, effectiveToken);
                    }
                }
                catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !effectiveToken.IsCancellationRequested)
                {
                    await response.WriteAsync(": keep-alive\n\n", Encoding.UTF8, effectiveToken);
                    await response.Body.FlushAsync(effectiveToken);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Normal client disconnect or socket abort
        }
        finally
        {
            lock (_stateLock)
            {
                _subscribers.Remove(subReg);
                channel.Writer.TryComplete();
            }
        }
    }

    public void BroadcastEvent(string eventType, object? data, bool loopbackOnly = false)
    {
        // Pairing events are private regardless of the caller's flag and never get a
        // state revision or enter public replay.
        loopbackOnly |= eventType.StartsWith("pairing.", StringComparison.OrdinalIgnoreCase) ||
                        eventType.StartsWith("pairing_", StringComparison.OrdinalIgnoreCase);
        lock (_stateLock)
        {
            BroadcastLocked(new SseMessage(eventType, data), loopbackOnly);
        }
    }

    private void BroadcastLocked(SseMessage message, bool loopbackOnly = false)
    {
        foreach (var (sub, disconnectCts) in _subscribers)
        {
            if ((loopbackOnly && !sub.IsLoopbackManagement) || disconnectCts.IsCancellationRequested)
            {
                continue;
            }
            if (!sub.Channel.Writer.TryWrite(message))
            {
                // Do not silently drop deltas or grow memory indefinitely. Reconnect
                // will either replay the missed deltas or provide a full snapshot.
                _ = disconnectCts.CancelAsync();
            }
        }
    }

    private static async Task WriteSseMessageAsync(HttpResponse response, SseMessage msg, CancellationToken ct)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(msg.Id))
        {
            sb.Append("id: ").Append(msg.Id).Append('\n');
        }
        if (!string.IsNullOrEmpty(msg.Event))
        {
            sb.Append("event: ").Append(msg.Event).Append('\n');
        }
        var json = JsonSerializer.Serialize(msg.Data);
        sb.Append("data: ").Append(json).Append("\n\n");

        await response.WriteAsync(sb.ToString(), Encoding.UTF8, ct);
        await response.Body.FlushAsync(ct);
    }
}
