using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using EzWin.Desktop.Clients;
using Xunit;

namespace EzWin.Desktop.Tests.Fakes;

internal sealed class HostBoundary : HttpMessageHandler
{
    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);
    private readonly ConcurrentDictionary<(HttpMethod, string), Func<Request, Task<HttpResponseMessage>>> _routes = new();
    private readonly ConcurrentQueue<Request> _requests = new();
    private readonly Channel<EventStream> _connections = Channel.CreateUnbounded<EventStream>();
    private readonly HttpClient _http;

    public HostBoundary(string? address = "http://127.0.0.1:8080")
    {
        _http = new HttpClient(this, disposeHandler: false);
        Client = new EzWinHostClient(_http, address);
        Get("/api/v3/catalog", """{"plugins":[]}""");
        Get("/api/v3/state", """{"revision":0,"states":{}}""");
        Get("/api/v3/identity", """{"displayName":"Desk PC","protocolVersion":"v3"}""");
        Get("/api/v3/admin/pairing/requests", """{"requests":[]}""");
        Get("/api/v3/devices", """{"devices":[]}""");
    }

    public EzWinHostClient Client { get; }

    public IEnumerable<Request> Requests(HttpMethod method, string path) =>
        _requests.Where(request => request.Method == method && request.Uri.PathAndQuery == path);

    public void Get(string path, string body) => Reply(HttpMethod.Get, path, body);

    public void Reply(HttpMethod method, string path, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Route(method, path, _ => Task.FromResult(Json(body, status)));

    public void Route(HttpMethod method, string path, Func<Request, Task<HttpResponseMessage>> respond) =>
        _routes[(method, path)] = respond;

    public async Task<EventStream> ConnectionAsync() =>
        await _connections.Reader.ReadAsync().AsTask().WaitAsync(Deadline);

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
    {
        var content = message.Content;
        var request = new Request(message.Method, message.RequestUri!,
            content?.Headers.ContentType?.ToString(), content == null ? [] : await content.ReadAsByteArrayAsync(ct));
        _requests.Enqueue(request);
        if (_routes.TryGetValue((request.Method, request.Uri.PathAndQuery), out var respond))
            return await respond(request);
        if (request.Method == HttpMethod.Get && request.Uri.AbsolutePath == "/api/v3/events")
        {
            var stream = new EventStream();
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentType = new("text/event-stream");
            _connections.Writer.TryWrite(stream);
            return response;
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _http.Dispose();
        base.Dispose(disposing);
    }

    internal sealed record Request(HttpMethod Method, Uri Uri, string? ContentType, byte[] Body)
    {
        public string Text => Encoding.UTF8.GetString(Body);
        public void AssertJson(string expected) =>
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(Text)), $"Expected {expected}, sent {Text}");
    }

    internal sealed class EventStream : Stream
    {
        private readonly Channel<(byte[]? Bytes, TaskCompletionSource? Barrier)> _frames =
            Channel.CreateUnbounded<(byte[]?, TaskCompletionSource?)>();
        private ReadOnlyMemory<byte> _pending;
        private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reading => _reading.Task.WaitAsync(Deadline);
        public Task Closed => _closed.Task.WaitAsync(Deadline);
        public void Send(string type, string json) => WriteFrame($"event: {type}\ndata: {json}\n\n");
        public void WriteFrame(string frame) => Assert.True(_frames.Writer.TryWrite((Encoding.UTF8.GetBytes(frame), null)));
        public void Disconnect() => _frames.Writer.TryComplete();

        // A server-side read barrier: the client has finished dispatching every prior complete frame.
        public Task AfterFramesAsync()
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.True(_frames.Writer.TryWrite((null, reached)));
            return reached.Task.WaitAsync(Deadline);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            _reading.TrySetResult();
            while (_pending.IsEmpty)
            {
                if (!await _frames.Reader.WaitToReadAsync(ct).ConfigureAwait(false)) return 0;
                if (!_frames.Reader.TryRead(out var next)) continue;
                next.Barrier?.TrySetResult();
                _pending = next.Bytes;
            }
            var length = Math.Min(_pending.Length, buffer.Length);
            _pending[..length].CopyTo(buffer);
            _pending = _pending[length..];
            return length;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disconnect();
                _closed.TrySetResult();
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

internal sealed class UiThread : SynchronizationContext, IDisposable
{
    private readonly Channel<(SendOrPostCallback Callback, object? State)> _queue =
        Channel.CreateUnbounded<(SendOrPostCallback, object?)>();
    private readonly Thread _thread;

    public UiThread()
    {
        _thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            while (_queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                while (_queue.Reader.TryRead(out var work)) work.Callback(work.State);
        }) { IsBackground = true };
        _thread.Start();
    }

    public override void Post(SendOrPostCallback callback, object? state) => _queue.Writer.TryWrite((callback, state));

    public Task InvokeAsync(Func<Task> action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { await action(); completed.TrySetResult(); }
            catch (Exception ex) { completed.TrySetException(ex); }
        }, null);
        return completed.Task.WaitAsync(HostBoundary.Deadline);
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _thread.Join(HostBoundary.Deadline);
    }
}
