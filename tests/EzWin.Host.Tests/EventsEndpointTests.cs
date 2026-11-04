using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class EventsEndpointTests : IClassFixture<EzWinHostFixture>
{
    private readonly EzWinHostFixture _fixture;

    public EventsEndpointTests(EzWinHostFixture fixture)
    {
        _fixture = fixture;
    }

    private HttpClient CreateCustomClient(int heartbeatIntervalMs = 15000)
    {
        var factory = _fixture.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["StateHub:HeartbeatIntervalMs"] = heartbeatIntervalMs.ToString()
                });
            });
        });
        return factory.CreateClient();
    }

    public record SseRawMessage(string? Id, string? Event, string? Data, bool IsComment, string? Comment);

    private static async Task<SseRawMessage?> ReadNextSseMessageAsync(StreamReader reader, CancellationToken ct)
    {
        string? id = null;
        string? eventType = null;
        var dataLines = new List<string>();
        string? comment = null;

        while (!reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;

            if (string.IsNullOrEmpty(line))
            {
                if (id != null || eventType != null || dataLines.Count > 0)
                {
                    return new SseRawMessage(id, eventType, string.Join("\n", dataLines), false, null);
                }
                if (comment != null)
                {
                    return new SseRawMessage(null, null, null, true, comment);
                }
                continue;
            }

            if (line.StartsWith(':'))
            {
                comment = line.Substring(1).Trim();
                continue;
            }

            if (line.StartsWith("id:"))
            {
                id = line.Substring(3).Trim();
            }
            else if (line.StartsWith("event:"))
            {
                eventType = line.Substring(6).Trim();
            }
            else if (line.StartsWith("data:"))
            {
                dataLines.Add(line.Substring(5).Trim());
            }
        }

        return null;
    }

    [Fact]
    public async Task EventsStream_HasCorrectContentTypeAndReceivesHeartbeat()
    {
        // Use fast heartbeat (80ms) to verify keep-alive comment without long delays
        using var client = CreateCustomClient(heartbeatIntervalMs: 80);

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        // Read until we encounter a keep-alive comment
        SseRawMessage? keepAliveMsg = null;
        while (!cts.IsCancellationRequested)
        {
            var msg = await ReadNextSseMessageAsync(reader, cts.Token);
            if (msg != null && msg.IsComment && msg.Comment == "keep-alive")
            {
                keepAliveMsg = msg;
                break;
            }
        }

        Assert.NotNull(keepAliveMsg);
        Assert.True(keepAliveMsg.IsComment);
        Assert.Equal("keep-alive", keepAliveMsg.Comment);
    }

    [Fact]
    public async Task EventsStream_BroadcastsStateChangedEvent_WhenPluginPublishesState()
    {
        using var client = CreateCustomClient(heartbeatIntervalMs: 5000);

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        using var sseResponse = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, sseResponse.StatusCode);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var stream = await sseResponse.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        // In background / concurrently, trigger state publication
        var triggerTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var cmdResp = await client.PostAsJsonAsync("/api/v3/commands/test.plugin-a/publish_state", new
            {
                status = "playing",
                volume = 85
            });
            Assert.Equal(HttpStatusCode.OK, cmdResp.StatusCode);
        });

        SseRawMessage? stateEventMsg = null;
        while (!cts.IsCancellationRequested)
        {
            var msg = await ReadNextSseMessageAsync(reader, cts.Token);
            if (msg != null && msg.Event == "state_changed")
            {
                stateEventMsg = msg;
                break;
            }
        }

        await triggerTask;

        Assert.NotNull(stateEventMsg);
        Assert.Equal("state_changed", stateEventMsg.Event);
        Assert.False(string.IsNullOrEmpty(stateEventMsg.Data));

        var parsed = JsonSerializer.Deserialize<StateChangedEvent>(stateEventMsg.Data!);
        Assert.NotNull(parsed);
        Assert.Equal("test.plugin-a", parsed.PluginId);
        Assert.True(parsed.Revision > 0);

        var stateJson = JsonSerializer.Serialize(parsed.State);
        Assert.Contains("playing", stateJson);
        Assert.Contains("85", stateJson);
    }

    [Fact]
    public async Task EventsStream_BroadcastsCatalogChangedEvent()
    {
        var factory = _fixture.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["StateHub:HeartbeatIntervalMs"] = "5000"
                });
            });
        });
        using var client = factory.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        using var sseResponse = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, sseResponse.StatusCode);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var stream = await sseResponse.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        // Notify catalog changed from StateHub
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            var stateHub = factory.Services.GetRequiredService<IStateHub>();
            stateHub.NotifyCatalogChanged();
        });

        SseRawMessage? catalogMsg = null;
        while (!cts.IsCancellationRequested)
        {
            var msg = await ReadNextSseMessageAsync(reader, cts.Token);
            if (msg != null && msg.Event == "catalog_changed")
            {
                catalogMsg = msg;
                break;
            }
        }

        Assert.NotNull(catalogMsg);
        Assert.Equal("catalog_changed", catalogMsg.Event);
    }

    [Fact]
    public async Task EventsStream_ReplaysRecentEvents_WhenSinceParameterProvided()
    {
        var factory = _fixture.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["StateHub:HeartbeatIntervalMs"] = "5000"
                });
            });
        });
        using var client = factory.CreateClient();

        // Fetch current revision
        var initialResp = await client.GetAsync("/api/v3/state");
        var initialSnapshot = await initialResp.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(initialSnapshot);
        var baseRevision = initialSnapshot.Revision;

        // Publish a state event
        var cmdResp = await client.PostAsJsonAsync("/api/v3/commands/test.plugin-a/publish_state", new
        {
            replayMarker = "catch-me-up"
        });
        Assert.Equal(HttpStatusCode.OK, cmdResp.StatusCode);

        // Now connect with ?since=baseRevision
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v3/events?since={baseRevision}");
        using var sseResponse = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, sseResponse.StatusCode);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var stream = await sseResponse.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        SseRawMessage? replayedMsg = null;
        while (!cts.IsCancellationRequested)
        {
            var msg = await ReadNextSseMessageAsync(reader, cts.Token);
            if (msg != null && msg.Event == "state_changed")
            {
                replayedMsg = msg;
                break;
            }
        }

        Assert.NotNull(replayedMsg);
        Assert.Contains("catch-me-up", replayedMsg.Data!);
    }

    [Fact]
    public async Task EventsStream_MultipleSubscribers_BothReceiveBroadcast()
    {
        var factory = _fixture.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["StateHub:HeartbeatIntervalMs"] = "5000"
                });
            });
        });

        using var client1 = factory.CreateClient();
        using var client2 = factory.CreateClient();

        using var resp1 = await client1.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/v3/events"), HttpCompletionOption.ResponseHeadersRead);
        using var resp2 = await client2.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/v3/events"), HttpCompletionOption.ResponseHeadersRead);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        using var stream1 = await resp1.Content.ReadAsStreamAsync(cts.Token);
        using var stream2 = await resp2.Content.ReadAsStreamAsync(cts.Token);

        using var reader1 = new StreamReader(stream1);
        using var reader2 = new StreamReader(stream2);

        // Trigger state publish on Plugin B
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            var cmdResp = await client1.PostAsJsonAsync("/api/v3/commands/test.plugin-b/publish_state", new
            {
                multicast = "success"
            });
            Assert.Equal(HttpStatusCode.OK, cmdResp.StatusCode);
        });

        // Both readers should receive the event
        var readTask1 = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var msg = await ReadNextSseMessageAsync(reader1, cts.Token);
                if (msg != null && msg.Event == "state_changed") return msg;
            }
            return null;
        });

        var readTask2 = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var msg = await ReadNextSseMessageAsync(reader2, cts.Token);
                if (msg != null && msg.Event == "state_changed") return msg;
            }
            return null;
        });

        await Task.WhenAll(readTask1, readTask2);

        var msg1 = await readTask1;
        var msg2 = await readTask2;

        Assert.NotNull(msg1);
        Assert.NotNull(msg2);
        Assert.Equal(msg1.Data, msg2.Data);
        Assert.Contains("multicast", msg1.Data!);
    }
}
