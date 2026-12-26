using System.IO.Pipes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace EzWin.Host.Tests;

public class SseEventStreamAndCommandDispatcherTests
{
    private const string A = "sample.plugin-a";

    [Fact]
    public async Task ReconnectReplaysOrderedChangesAndFinalRevisionMatchesTheAuthoritativeSnapshot()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        var initial = (await SnapshotAsync(client))["revision"]!.GetValue<long>();
        await PublishAsync(client, 7);
        await PublishAsync(client, 11);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var events = await HostEvents.OpenAsync(client, deadline.Token, initial);
        var first = await events.ReadUntilAsync("state_changed", deadline.Token);
        var second = await events.ReadUntilAsync("state_changed", deadline.Token);
        Assert.Equal(new[] { 7, 11 }, new[] { Step(first), Step(second) });
        Assert.True(initial < first.Revision && first.Revision < second.Revision);
        Assert.Equal(A, second.Payload["pluginId"]!.GetValue<string>());
        var current = await SnapshotAsync(client);
        Assert.Equal(second.Revision, current["revision"]!.GetValue<long>());
        Assert.Equal(11, current["states"]![A]!["step"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreplayableCursorGetsLatestFullSnapshot(bool futureCursor)
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        var initial = (await SnapshotAsync(client))["revision"]!.GetValue<long>();
        using var burst = await client.PluginCommandAsync(A, "burst");
        burst.EnsureSuccessStatusCode();
        var current = await SnapshotAsync(client);
        var revision = current["revision"]!.GetValue<long>();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var events = await HostEvents.OpenAsync(client, deadline.Token, futureCursor ? revision + 1 : initial);
        var frame = await events.ReadAsync(deadline.Token);
        Assert.NotNull(frame);
        Assert.Equal("state.snapshot", frame.Type);
        Assert.Equal(revision, frame.Revision);
        Assert.True(JsonNode.DeepEquals(current, frame.Payload));
        Assert.Equal(256, frame.Payload["states"]![A]!["step"]!.GetValue<int>());
    }

    [Fact]
    public async Task BlockedTransportDoesNotBlockPublishAndReconnectRecoversCurrentState()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new TestHostFixture(transport: async (context, next) =>
        {
            if (!context.Request.Query.ContainsKey("slow")) { await next(context); return; }
            var original = context.Response.Body;
            using var transport = new StalledWriteStream(original, blocked);
            context.Response.Body = transport;
            try { await next(context); }
            finally { context.Response.Body = original; }
        });
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        var start = (await SnapshotAsync(client))["revision"]!.GetValue<long>();
        using var stalled = await client.GetAsync("/api/v3/events?slow=1", HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        stalled.EnsureSuccessStatusCode();
        await PublishAsync(client, 1);
        await blocked.Task.WaitAsync(deadline.Token);
        using var burst = await client.PluginCommandAsync(A, "burst", cancellationToken: deadline.Token);
        burst.EnsureSuccessStatusCode();
        using var stalledReader = new StreamReader(await stalled.Content.ReadAsStreamAsync(deadline.Token));
        Assert.Null(await stalledReader.ReadLineAsync(deadline.Token));

        using var recovered = await HostEvents.OpenAsync(client, deadline.Token, start);
        var current = await recovered.ReadUntilAsync("state.snapshot", deadline.Token);
        Assert.Equal(256, current.Payload["states"]![A]!["step"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("null")] // JSON null is not omitted arguments
    [InlineData("{}")] // required
    [InlineData("{\"message\":17}")] // type
    [InlineData("{\"message\":\"ok\",\"count\":5}")] // range
    [InlineData("{\"message\":\"ok\",\"other\":true}")] // unknown field
    public async Task CommandArgumentsMustPassThePluginSchema(string invalid)
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        using var bad = await client.PluginCommandAsync(A, "echo", invalid);
        Assert.Equal("INVALID_ARGUMENTS", (await bad.JsonAsync(HttpStatusCode.BadRequest))["errorCode"]!.GetValue<string>());
        using var good = await client.PluginCommandAsync(A, "echo", """{"message":"tick","count":3}""");
        Assert.Equal("tickticktick", (await good.JsonAsync())["data"]!["reply"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("sample.missing", "echo", "PLUGIN_NOT_FOUND")]
    [InlineData(A, "missing", "COMMAND_NOT_FOUND")]
    public async Task MissingTargetsAreDistinguishedInTheCommandResponse(string plugin, string command, string error)
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        using var response = await client.PluginCommandAsync(plugin, command);
        Assert.Equal(error, (await response.JsonAsync(HttpStatusCode.NotFound))["errorCode"]!.GetValue<string>());
    }

    [Fact]
    public async Task TimedOutCommandKeepsConfigurationBusyUntilItActuallyFinishes()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        const string configPath = $"/api/v3/admin/plugins/{A}/config";
        var config = new { intervalSeconds = 21 };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var events = await HostEvents.OpenAsync(client, deadline.Token);
        using var gate = new CommandGate();
        var running = client.PluginCommandAsync(A, "timeout", gate.Arguments, deadline.Token);
        await gate.WaitForCommandAsync(deadline.Token);
        using var response = await running;
        Assert.Equal("TIMEOUT", (await response.JsonAsync(HttpStatusCode.GatewayTimeout))["errorCode"]!.GetValue<string>());
        using var concurrent = await client.PluginCommandAsync(A, "echo", """{"message":"parallel"}""", deadline.Token);
        Assert.Equal("parallel", (await concurrent.JsonAsync())["data"]!["reply"]!.GetValue<string>());
        using var busy = await client.PutAsJsonAsync(configPath, config, deadline.Token);
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Null((await client.GetFromJsonAsync<JsonNode>(configPath, deadline.Token))!["intervalSeconds"]);

        await gate.ReleaseAsync(deadline.Token);
        var completed = await events.ReadUntilAsync("state_changed", deadline.Token);
        Assert.Equal("completed", completed.Payload["state"]!["status"]!.GetValue<string>());

        // The plugin publishes completion before returning. The first accepted write confirms
        // that the Host has also released the slot; a final in-flight conflict is still valid.
        while (true)
        {
            using var saved = await client.PutAsJsonAsync(configPath, config, deadline.Token);
            if (saved.StatusCode == HttpStatusCode.Conflict && !deadline.IsCancellationRequested) continue;
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            break;
        }
        Assert.Equal(21, (await client.GetFromJsonAsync<JsonNode>(configPath, deadline.Token))!["intervalSeconds"]!.GetValue<int>());
    }

    [Fact]
    public async Task OverlappingExclusiveCallIsRejectedAndCanBeRetriedAfterCompletion()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var gate = new CommandGate();
        var running = client.PluginCommandAsync(A, "hold", gate.Arguments, deadline.Token);
        await gate.WaitForCommandAsync(deadline.Token);
        using var busy = await client.PluginCommandAsync(A, "echo", """{"message":"retry"}""", deadline.Token);
        Assert.Equal("PLUGIN_BUSY", (await busy.JsonAsync(HttpStatusCode.Conflict))["errorCode"]!.GetValue<string>());
        await gate.ReleaseAsync(deadline.Token);
        using var finished = await running;
        finished.EnsureSuccessStatusCode();
        using var accepted = await client.PluginCommandAsync(A, "echo", """{"message":"retry"}""", deadline.Token);
        Assert.Equal("retry", (await accepted.JsonAsync())["data"]!["reply"]!.GetValue<string>());
    }

    [Fact]
    public async Task AcceptedCommandPublishesCompletionAfterItsRequestDisconnects()
    {
        using var disconnect = new CancellationTokenSource();
        using var host = new TestHostFixture(transport: async (context, next) =>
        {
            if (!context.Request.Path.Value!.EndsWith("/hold", StringComparison.Ordinal)) { await next(context); return; }
            // Propagate the in-memory peer's disconnect to both server and client transport.
            using var abort = disconnect.Token.Register(context.Abort);
            await next(context);
        });
        host.DeployPlugin(A);
        using var client = host.CreateLoopbackClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var events = await HostEvents.OpenAsync(client, deadline.Token);
        using var gate = new CommandGate();
        var running = client.PluginCommandAsync(A, "hold", gate.Arguments, disconnect.Token);
        await gate.WaitForCommandAsync(deadline.Token);
        await disconnect.CancelAsync();
        var clientError = await Record.ExceptionAsync(async () => await running.WaitAsync(deadline.Token));
        Assert.True(!deadline.IsCancellationRequested && clientError is (IOException or OperationCanceledException),
            "The client must disconnect before the command is released.");
        await gate.ReleaseAsync(deadline.Token);
        var completed = await events.ReadUntilAsync("state_changed", deadline.Token);
        Assert.Equal("completed", completed.Payload["state"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task CrossPluginCallsReturnTheTargetResultAndRespectTargetDisablement()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        host.DeployPlugin("sample.plugin-b");
        using var client = host.CreateLoopbackClient();
        const string arguments = """{"a":15,"b":27}""";
        using var result = await client.PluginCommandAsync(A, "add_from_b", arguments);
        Assert.Equal(42, (await result.JsonAsync())["data"]!["sum"]!.GetValue<double>());
        using var disable = await client.PostAsync("/api/v3/admin/plugins/sample.plugin-b/disable", null);
        disable.EnsureSuccessStatusCode();
        using var rejected = await client.PluginCommandAsync(A, "add_from_b", arguments);
        Assert.Equal("PLUGIN_DISABLED", (await rejected.JsonAsync(HttpStatusCode.BadRequest))["errorCode"]!.GetValue<string>());
    }

    private static async Task<JsonNode> SnapshotAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonNode>("/api/v3/state"))!;

    private static async Task PublishAsync(HttpClient client, int step)
    {
        using var response = await client.PluginCommandAsync(A, "publish", JsonSerializer.Serialize(new { step }));
        response.EnsureSuccessStatusCode();
    }

    private static int Step(HostEvents.Frame frame) => frame.Payload["state"]!["step"]!.GetValue<int>();

    private sealed class CommandGate : IDisposable
    {
        private readonly string _name = "EzWinCommandGate_" + Guid.NewGuid().ToString("N");
        private readonly NamedPipeServerStream _server;
        public CommandGate() => _server = new NamedPipeServerStream(_name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        public string Arguments => JsonSerializer.Serialize(new { pipe = _name });

        public async Task WaitForCommandAsync(CancellationToken cancellationToken)
        {
            await _server.WaitForConnectionAsync(cancellationToken);
            var started = new byte[1];
            await _server.ReadExactlyAsync(started, cancellationToken);
        }

        public ValueTask ReleaseAsync(CancellationToken cancellationToken) => _server.WriteAsync(new byte[] { 1 }, cancellationToken);
        public void Dispose() => _server.Dispose();
    }

    private sealed class StalledWriteStream(Stream stream, TaskCompletionSource blocked) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override Task FlushAsync(CancellationToken cancellationToken) => stream.FlushAsync(cancellationToken);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            blocked.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
