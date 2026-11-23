using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Plugins;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.Extensions.DependencyInjection;
using TestPluginA;
using Xunit;

namespace EzWin.Host.Tests;

public class SseEventStreamAndCommandDispatcherTests
{
    private static TestHostFixture CreateFixtureWithTestPlugins()
    {
        var fixture = new TestHostFixture();
        fixture.DeployPlugin("test.plugin-a");
        fixture.DeployPlugin("test.plugin-b");

        // Force plugin discovery and loading
        var pluginManager = fixture.Factory.Services.GetRequiredService<PluginManager>();
        pluginManager.StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        return fixture;
    }

    [Fact]
    public async Task StateSnapshotAndRevision_IncrementsMonotonicallyOnPublish()
    {
        // MEDIA-11, D-001, HOST-06: State snapshot has monotonic global revision
        using var fixture = CreateFixtureWithTestPlugins();
        using var client = fixture.CreateLoopbackClient();

        var stateHub = fixture.Factory.Services.GetRequiredService<IStateHub>();
        var r1 = stateHub.CurrentRevision;

        stateHub.PublishState("test.plugin-a", new { count = 1 });
        var r2 = stateHub.CurrentRevision;

        stateHub.PublishState("test.plugin-a", new { count = 2 });
        var r3 = stateHub.CurrentRevision;

        Assert.True(r2 > r1, $"Revision must strictly increase: r1={r1}, r2={r2}");
        Assert.True(r3 > r2, $"Revision must strictly increase: r2={r2}, r3={r3}");

        var stateRes = await client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);

        var json = JsonNode.Parse(await stateRes.Content.ReadAsStringAsync())!;
        var revision = json["revision"]?.GetValue<long>();
        Assert.Equal(r3, revision);
    }

    [Fact]
    public async Task SseEventsEndpoint_ReplaysMissedEventsWhenSinceRevisionSpecified()
    {
        // MEDIA-12, D-001: GET /api/v3/events?since={rev} replays buffer
        using var fixture = CreateFixtureWithTestPlugins();
        var stateHub = fixture.Factory.Services.GetRequiredService<IStateHub>();

        var baseRev = stateHub.CurrentRevision;
        stateHub.PublishState("test.plugin-a", new { step = "alpha" });
        stateHub.PublishState("test.plugin-a", new { step = "beta" });

        using var client = fixture.CreateLoopbackClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v3/events?since={baseRev}");
        using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        var receivedLines = new StringBuilder();
        while (!cts.IsCancellationRequested && !reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync(cts.Token);
            if (line != null)
            {
                receivedLines.AppendLine(line);
                if (receivedLines.ToString().Contains("beta"))
                {
                    break;
                }
            }
        }

        var fullOutput = receivedLines.ToString();
        Assert.Contains("state_changed", fullOutput);
        Assert.Contains("alpha", fullOutput);
        Assert.Contains("beta", fullOutput);
    }

    [Fact]
    public async Task CommandDispatcher_SynchronouslyExecutesAndValidatesSchema()
    {
        // CMD-01, CMD-02, D-001: Sync execution, parameters schema validation
        using var fixture = CreateFixtureWithTestPlugins();
        using var client = fixture.CreateLoopbackClient();

        // 1. Success with valid arguments
        var validPayload = new { message = "Hello from test", count = 3 };
        var validContent = new StringContent(JsonSerializer.Serialize(validPayload), Encoding.UTF8, "application/json");
        var res = await client.PostAsync("/api/v3/commands/test.plugin-a/echo", validContent);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var result = JsonSerializer.Deserialize<CommandExecutionResponse>(await res.Content.ReadAsStringAsync(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Contains("Hello from test", result.Data?.ToString());

        // 2. Schema validation failure (missing required 'message') -> 400 Bad Request
        var invalidPayload = new { count = 3 };
        var invalidContent = new StringContent(JsonSerializer.Serialize(invalidPayload), Encoding.UTF8, "application/json");
        var invalidRes = await client.PostAsync("/api/v3/commands/test.plugin-a/echo", invalidContent);
        Assert.Equal(HttpStatusCode.BadRequest, invalidRes.StatusCode);

        // 3. Unknown command -> 404 Not Found
        var unknownCmdRes = await client.PostAsync("/api/v3/commands/test.plugin-a/non_existent_cmd", null);
        Assert.Equal(HttpStatusCode.NotFound, unknownCmdRes.StatusCode);

        // 4. Unknown plugin -> 404 Not Found
        var unknownPluginRes = await client.PostAsync("/api/v3/commands/non.existent.plugin/any_cmd", null);
        Assert.Equal(HttpStatusCode.NotFound, unknownPluginRes.StatusCode);
    }

    [Fact]
    public async Task CommandDispatcher_TimeoutHandling_Returns504GatewayTimeout()
    {
        // D-001, Table 2: COMMAND_TIMEOUT -> HTTP 504
        using var fixture = CreateFixtureWithTestPlugins();
        using var client = fixture.CreateLoopbackClient();

        // test.plugin-a has timeout_test command configured with 1s timeout, sleeps 2.5s
        var res = await client.PostAsync("/api/v3/commands/test.plugin-a/timeout_test", null);
        Assert.Equal(HttpStatusCode.GatewayTimeout, res.StatusCode);

        var result = JsonSerializer.Deserialize<CommandExecutionResponse>(await res.Content.ReadAsStringAsync(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("TIMEOUT", result.ErrorCode);
    }

    [Fact]
    public async Task ClientDisconnectDurability_ServerCompletesCommandWhenClientAborts()
    {
        // RISK-01, CMD-19, D-001:
        // When client aborts HTTP request mid-flight, server CancellationToken is independent
        using var fixture = CreateFixtureWithTestPlugins();
        using var client = fixture.CreateLoopbackClient();
        var tempFile = Path.Combine(Path.GetTempPath(), "completion_" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var payload = new { completionFile = tempFile };
            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            // Start long-running command (takes 400ms in PluginA)
            using var clientCts = new CancellationTokenSource();
            var postTask = client.PostAsync("/api/v3/commands/test.plugin-a/long_running", content, clientCts.Token);

            // Abort client request after 50ms (simulating phone screen lock / network drop)
            await Task.Delay(50);
            clientCts.Cancel();

            // Client request throws OperationCanceledException
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await postTask);

            // Wait for server's independent execution to finish (~400ms)
            var completed = false;
            for (int i = 0; i < 20; i++)
            {
                if (File.Exists(tempFile))
                {
                    completed = true;
                    break;
                }
                await Task.Delay(50);
            }

            // Assert: Server command was NOT aborted by RequestAborted and successfully completed!
            Assert.True(completed, "Server execution MUST survive client HTTP disconnection (RISK-01).");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
    [Fact]
    public async Task CrossPluginCommandInvocation_RoutesCorrectlyThroughHostBus()
    {
        // D-001, D-004, HOST-09: hostContext.InvokeCommandAsync calls other plugin via host
        using var fixture = CreateFixtureWithTestPlugins();
        using var client = fixture.CreateLoopbackClient();

        // PluginA 'call_plugin_b' invokes PluginB 'add' with a=15, b=27
        var payload = new { a = 15, b = 27 };
        var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var res = await client.PostAsync("/api/v3/commands/test.plugin-a/call_plugin_b", content);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.True(json["success"]?.GetValue<bool>());

        var sum = json["data"]?["sum"]?.GetValue<double>();
        Assert.Equal(42.0, sum);
    }
}
