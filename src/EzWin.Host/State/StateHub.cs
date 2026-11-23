using System.Collections.Concurrent;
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
    private readonly StateHubOptions _options;
    private readonly ILogger<StateHub> _logger;
    private readonly TimeSpan _heartbeatInterval;

    private readonly object _stateLock = new();
    private long _revision;
    private readonly Dictionary<string, object> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<StateChangedEvent> _replayBuffer = new();
    private const int MaxReplaySize = 128;

    public record SubscriberRegistration(Channel<SseMessage> Channel, string? DeviceId, bool IsLoopbackManagement);
    private readonly ConcurrentDictionary<SubscriberRegistration, byte> _subscribers = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<CancellationTokenSource, byte>> _deviceCtsMap = new(StringComparer.OrdinalIgnoreCase);

    public record SseMessage(string Event, object? Data, string? Id = null);

    public StateHub(IOptions<StateHubOptions> options, ILogger<StateHub> logger)
    {
        _options = options.Value;
        _logger = logger;
        _heartbeatInterval = _options.HeartbeatInterval;
    }

    public long CurrentRevision
    {
        get
        {
            lock (_stateLock)
            {
                return _revision;
            }
        }
    }

    public void PublishState(string pluginId, object state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(state);

        StateChangedEvent stateEvent;

        lock (_stateLock)
        {
            _revision++;
            _states[pluginId] = state;

            stateEvent = new StateChangedEvent
            {
                Revision = _revision,
                PluginId = pluginId,
                State = state
            };

            _replayBuffer.AddLast(stateEvent);
            if (_replayBuffer.Count > MaxReplaySize)
            {
                _replayBuffer.RemoveFirst();
            }
        }

        _logger.LogDebug("Plugin '{PluginId}' state updated at revision {Revision}", pluginId, stateEvent.Revision);
        Broadcast(new SseMessage("state_changed", stateEvent, stateEvent.Revision.ToString()));
    }

    public StateSnapshotResponse GetSnapshot()
    {
        lock (_stateLock)
        {
            return new StateSnapshotResponse
            {
                Revision = _revision,
                States = new Dictionary<string, object>(_states, StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    public void NotifyCatalogChanged(string? pluginId = null)
    {
        _logger.LogDebug("Broadcasting catalog_changed notification (plugin: {PluginId})", pluginId);
        var evt = new CatalogChangedEvent { PluginId = pluginId };
        Broadcast(new SseMessage("catalog_changed", evt));
        Broadcast(new SseMessage("plugin.catalog_changed", evt));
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
            _states.Remove(pluginId);
        }
    }

    public Task SubscribeAsync(HttpResponse response, long? since, CancellationToken cancellationToken)
    {
        return SubscribeAsync(response, since, null, false, cancellationToken);
    }

    public Task SubscribeAsync(HttpResponse response, long? since, string? deviceId, CancellationToken cancellationToken)
    {
        return SubscribeAsync(response, since, deviceId, false, cancellationToken);
    }

    public void DisconnectDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;

        if (_deviceCtsMap.TryRemove(deviceId, out var ctsMap))
        {
            _logger.LogInformation("Disconnecting all active SSE streams for device '{DeviceId}'", deviceId);
            foreach (var cts in ctsMap.Keys)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }
        }
    }

    public async Task SubscribeAsync(HttpResponse response, long? since, string? deviceId, bool isLoopbackManagement, CancellationToken cancellationToken)
    {
        using var disconnectCts = new CancellationTokenSource();
        using var effectiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, disconnectCts.Token);
        var effectiveToken = effectiveCts.Token;

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var ctsMap = _deviceCtsMap.GetOrAdd(deviceId, _ => new ConcurrentDictionary<CancellationTokenSource, byte>());
            ctsMap.TryAdd(disconnectCts, 0);
        }

        var channel = Channel.CreateUnbounded<SseMessage>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        if (since.HasValue)
        {
            lock (_stateLock)
            {
                foreach (var ev in _replayBuffer)
                {
                    if (ev.Revision > since.Value)
                    {
                        channel.Writer.TryWrite(new SseMessage("state_changed", ev, ev.Revision.ToString()));
                    }
                }
            }
        }

        var subReg = new SubscriberRegistration(channel, deviceId, isLoopbackManagement);
        _subscribers.TryAdd(subReg, 0);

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
            _subscribers.TryRemove(subReg, out _);
            channel.Writer.TryComplete();

            if (!string.IsNullOrWhiteSpace(deviceId) && _deviceCtsMap.TryGetValue(deviceId, out var ctsMap))
            {
                ctsMap.TryRemove(disconnectCts, out _);
                if (ctsMap.IsEmpty)
                {
                    _deviceCtsMap.TryRemove(deviceId, out _);
                }
            }
        }
    }

    public void BroadcastEvent(string eventType, object? data, bool loopbackOnly = false)
    {
        Broadcast(new SseMessage(eventType, data), loopbackOnly);
    }

    private void Broadcast(SseMessage message, bool loopbackOnly = false)
    {
        foreach (var sub in _subscribers.Keys)
        {
            if (loopbackOnly && !sub.IsLoopbackManagement)
            {
                continue;
            }
            sub.Channel.Writer.TryWrite(message);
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
