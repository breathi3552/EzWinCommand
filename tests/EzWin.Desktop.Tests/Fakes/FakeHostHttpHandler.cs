using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using EzWin.PluginAbstractions;
using EzWin.Protocol;

namespace EzWin.Desktop.Tests.Fakes;

public class SseEventChannelStream : Stream
{
    private readonly Channel<byte[]> _channel = Channel.CreateUnbounded<byte[]>();
    private byte[]? _currentChunk;
    private int _currentOffset;

    public void PushLine(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        _channel.Writer.TryWrite(bytes);
    }

    public void PushEvent(string eventType, string dataJson, long? id = null)
    {
        var sb = new StringBuilder();
        if (id.HasValue) sb.Append("id: ").Append(id.Value).Append('\n');
        sb.Append("event: ").Append(eventType).Append('\n');
        sb.Append("data: ").Append(dataJson).Append("\n\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        _channel.Writer.TryWrite(bytes);
    }

    public void Complete()
    {
        _channel.Writer.TryComplete();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_currentChunk == null || _currentOffset >= _currentChunk.Length)
        {
            try
            {
                if (!await _channel.Reader.WaitToReadAsync(cancellationToken))
                {
                    return 0;
                }
            }
            catch (OperationCanceledException)
            {
                return 0;
            }

            if (_channel.Reader.TryRead(out var chunk))
            {
                _currentChunk = chunk;
                _currentOffset = 0;
            }
        }

        int toCopy = Math.Min(buffer.Length, _currentChunk.Length - _currentOffset);
        _currentChunk.AsSpan(_currentOffset, toCopy).CopyTo(buffer.Span);
        _currentOffset += toCopy;
        return toCopy;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    protected override void Dispose(bool disposing)
    {
        Complete();
        base.Dispose(disposing);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            return ReadAsync(buffer.AsMemory(offset, count), cts.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

public record HttpRequestSnapshot(
    HttpMethod Method,
    string PathAndQuery,
    string? Body,
    HttpHeaders Headers
);

public class FakeHostHttpHandler : HttpMessageHandler
{
    private readonly object _lock = new();
    private readonly List<HttpRequestSnapshot> _requests = new();

    public IReadOnlyList<HttpRequestSnapshot> RecordedRequests
    {
        get { lock (_lock) return _requests.ToList(); }
    }

    private readonly List<SseEventChannelStream> _activeSseStreams = new();

    public ServerIdentityResponse IdentityResponse { get; set; } = new()
    {
        ServerId = "test-server-001",
        DisplayName = "EzWinCommand (Test-PC)",
        Port = 8080,
        Addresses = new List<string> { "127.0.0.1", "192.168.1.100" },
        ProtocolVersion = "v3"
    };

    public CatalogResponse CatalogResponse { get; set; } = new();
    public StateSnapshotResponse StateResponse { get; set; } = new() { Revision = 1 };
    public Func<string, string, object?, CommandResult>? CommandHandler { get; set; }

    public AdminPairingListResponse PairingRequestsResponse { get; set; } = new();
    public DeviceListResponse DevicesResponse { get; set; } = new();
    public AdminPluginListResponse AdminPluginsResponse { get; set; } = new();
    public Dictionary<string, string> PluginConfigs { get; } = new(StringComparer.OrdinalIgnoreCase);

    public StartupStatusDto StartupStatus { get; set; } = new() { IsEnabled = false, ExecutablePath = "C:\\Program Files\\EzWin\\EzWin.Host.exe" };
    public FirewallStatusDto FirewallStatus { get; set; } = new() { TcpRuleConfigured = true, MdnsRuleConfigured = true, Port = 8080 };
    public SystemSettingsDto SystemSettings { get; set; } = new() { Port = 8080, Host = "0.0.0.0" };
    public SystemLogsResponse SystemLogs { get; set; } = new() { TotalCount = 1, Lines = new List<string> { "[INFO] Host started." } };

    public Func<HttpRequestMessage, Task<HttpResponseMessage?>>? CustomRouteHandler { get; set; }

    public void PushSseEvent(string eventType, string dataJson, long? id = null)
    {
        lock (_lock)
        {
            foreach (var stream in _activeSseStreams)
            {
                try { stream.PushEvent(eventType, dataJson, id); } catch { }
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = null;
        if (request.Content != null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        var pathAndQuery = request.RequestUri?.PathAndQuery.TrimStart('/') ?? string.Empty;
        lock (_lock)
        {
            _requests.Add(new HttpRequestSnapshot(request.Method, pathAndQuery, body, request.Headers));
        }

        if (CustomRouteHandler != null)
        {
            var custom = await CustomRouteHandler(request);
            if (custom != null) return custom;
        }

        // SSE Events stream
        if (pathAndQuery.StartsWith("api/v3/events", StringComparison.OrdinalIgnoreCase))
        {
            var stream = new SseEventChannelStream();
            stream.PushLine(": connected\n");
            lock (_lock)
            {
                _activeSseStreams.Add(stream);
            }
            var sseResponse = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            };
            sseResponse.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
            return sseResponse;
        }

        // Ping
        if (pathAndQuery.Equals("ping", StringComparison.OrdinalIgnoreCase) || pathAndQuery.Equals("api/ping", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse(new PingResponse { Status = "ok", ServerId = IdentityResponse.ServerId, ServerName = IdentityResponse.DisplayName, Port = IdentityResponse.Port ?? 8080 });
        }

        // Identity
        if (pathAndQuery.Equals("api/v3/identity", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse(IdentityResponse);
        }

        // Catalog
        if (pathAndQuery.Equals("api/v3/catalog", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse(CatalogResponse);
        }

        // State
        if (pathAndQuery.Equals("api/v3/state", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse(StateResponse);
        }

        // Commands: api/v3/commands/{pluginId}/{commandId}
        if (pathAndQuery.StartsWith("api/v3/commands/", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
        {
            var parts = pathAndQuery["api/v3/commands/".Length..].Split('/');
            if (parts.Length >= 2)
            {
                var pluginId = parts[0];
                var commandId = parts[1];
                object? args = null;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    try { args = JsonDocument.Parse(body).RootElement.Clone(); } catch { }
                }

                var result = CommandHandler != null
                    ? CommandHandler(pluginId, commandId, args)
                    : CommandResult.Ok($"Command '{commandId}' succeeded.");

                return JsonResponse(result);
            }
        }

        // Admin Pairing Requests
        if (pathAndQuery.Equals("api/v3/admin/pairing/requests", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Get)
        {
            return JsonResponse(PairingRequestsResponse);
        }

        if (pathAndQuery.StartsWith("api/v3/admin/pairing/requests/", StringComparison.OrdinalIgnoreCase) &&
            (request.Method == HttpMethod.Delete || (request.Method == HttpMethod.Post && pathAndQuery.EndsWith("/cancel", StringComparison.OrdinalIgnoreCase))))
        {
            return new HttpResponseMessage(HttpStatusCode.OK);
        }

        // Devices (support both api/v3/devices and api/v3/admin/devices)
        if ((pathAndQuery.Equals("api/v3/devices", StringComparison.OrdinalIgnoreCase) || pathAndQuery.Equals("api/v3/admin/devices", StringComparison.OrdinalIgnoreCase)) && request.Method == HttpMethod.Get)
        {
            return JsonResponse(DevicesResponse);
        }

        var devPrefix = pathAndQuery.StartsWith("api/v3/devices/", StringComparison.OrdinalIgnoreCase)
            ? "api/v3/devices/"
            : pathAndQuery.StartsWith("api/v3/admin/devices/", StringComparison.OrdinalIgnoreCase)
                ? "api/v3/admin/devices/"
                : null;

        if (devPrefix != null)
        {
            var deviceId = pathAndQuery[devPrefix.Length..];
            if (request.Method == HttpMethod.Delete)
            {
                var existing = DevicesResponse.Devices.FirstOrDefault(d => d.DeviceId == deviceId);
                if (existing != null) DevicesResponse.Devices.Remove(existing);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (request.Method == HttpMethod.Put || request.Method == HttpMethod.Patch)
            {
                string newName = "Renamed Device";
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("deviceName", out var p) || doc.RootElement.TryGetProperty("device_name", out p))
                    {
                        newName = p.GetString() ?? newName;
                    }
                }
                var updated = new DeviceDto { DeviceId = deviceId, DeviceName = newName, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow };
                var existing = DevicesResponse.Devices.FirstOrDefault(d => d.DeviceId == deviceId);
                if (existing != null)
                {
                    existing.DeviceName = newName;
                }
                else
                {
                    DevicesResponse.Devices.Add(updated);
                }
                return JsonResponse(updated);
            }
        }

        // Admin Plugins
        if (pathAndQuery.Equals("api/v3/admin/plugins", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Get)
        {
            return JsonResponse(AdminPluginsResponse);
        }

        if (pathAndQuery.StartsWith("api/v3/admin/plugins/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = pathAndQuery["api/v3/admin/plugins/".Length..];
            if (rest.EndsWith("/enable", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
            {
                var pid = rest[..^"/enable".Length];
                return JsonResponse(new PluginLifecycleResponse { PluginId = pid, Status = "Running", IsEnabled = true });
            }
            if (rest.EndsWith("/disable", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
            {
                var pid = rest[..^"/disable".Length];
                return JsonResponse(new PluginLifecycleResponse { PluginId = pid, Status = "Disabled", IsEnabled = false });
            }
            if (rest.EndsWith("/uninstall", StringComparison.OrdinalIgnoreCase) && (request.Method == HttpMethod.Delete || request.Method == HttpMethod.Post))
            {
                var pid = rest[..^"/uninstall".Length];
                return JsonResponse(new PluginUninstallResponse { Success = true, PluginId = pid, RestartRequired = false });
            }
            if (rest.EndsWith("/config", StringComparison.OrdinalIgnoreCase))
            {
                var pid = rest[..^"/config".Length];
                if (request.Method == HttpMethod.Get)
                {
                    var cfg = PluginConfigs.TryGetValue(pid, out var c) ? c : "{}";
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(cfg, Encoding.UTF8, "application/json")
                    };
                }
                if (request.Method == HttpMethod.Put)
                {
                    PluginConfigs[pid] = body ?? "{}";
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }
            }
            if (rest.Equals("import", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
            {
                return JsonResponse(new PluginImportResponse { Success = true, PluginId = "imported.plugin", RestartRequired = false });
            }
        }
        // System Startup
        if (pathAndQuery.Equals("api/system/startup", StringComparison.OrdinalIgnoreCase) ||
            pathAndQuery.Equals("api/v3/admin/system/startup", StringComparison.OrdinalIgnoreCase))
        {
            if (request.Method == HttpMethod.Get)
            {
                return JsonResponse(StartupStatus);
            }
            if (request.Method == HttpMethod.Post)
            {
                bool enable = true;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("enabled", out var ep))
                    {
                        enable = ep.GetBoolean();
                    }
                }
                StartupStatus = new StartupStatusDto { IsEnabled = enable, ExecutablePath = StartupStatus.ExecutablePath };
                return JsonResponse(StartupStatus);
            }
        }

        // System Firewall
        if (pathAndQuery.StartsWith("api/system/firewall", StringComparison.OrdinalIgnoreCase) ||
            pathAndQuery.StartsWith("api/v3/admin/system/firewall", StringComparison.OrdinalIgnoreCase))
        {
            if (request.Method == HttpMethod.Get)
            {
                return JsonResponse(FirewallStatus);
            }
            if (request.Method == HttpMethod.Post)
            {
                return JsonResponse(new FirewallConfigureResponse
                {
                    AllSucceeded = true,
                    Results = new List<FirewallRuleResultDto>
                    {
                        new() { RuleName = "EzWinCommand HTTP Service (TCP-In)", Success = true }
                    }
                });
            }
        }

        // System Settings
        if (pathAndQuery.Equals("api/system/settings", StringComparison.OrdinalIgnoreCase) ||
            pathAndQuery.Equals("api/v3/admin/system/settings", StringComparison.OrdinalIgnoreCase))
        {
            if (request.Method == HttpMethod.Get)
            {
                return JsonResponse(SystemSettings);
            }
            if (request.Method == HttpMethod.Put)
            {
                int newPort = SystemSettings.Port;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("port", out var pp))
                    {
                        newPort = pp.GetInt32();
                    }
                }
                SystemSettings = new SystemSettingsDto { Port = newPort, Host = SystemSettings.Host };
                return JsonResponse(new UpdateSystemSettingsResponse { Success = true, RequiresRestart = true, ConfiguredPort = newPort, ConfiguredHost = SystemSettings.Host });
            }
        }

        // System Logs
        if ((pathAndQuery.StartsWith("api/system/logs", StringComparison.OrdinalIgnoreCase) || pathAndQuery.StartsWith("api/v3/admin/system/logs", StringComparison.OrdinalIgnoreCase)) && request.Method == HttpMethod.Get)
        {
            return JsonResponse(SystemLogs);
        }

        // System Restart
        if ((pathAndQuery.Equals("api/system/restart", StringComparison.OrdinalIgnoreCase) || pathAndQuery.Equals("api/v3/admin/system/restart", StringComparison.OrdinalIgnoreCase)) && request.Method == HttpMethod.Post)
        {
            return JsonResponse(new HostRestartResponse { Scheduled = true, Reason = "Settings updated", RestartCount = 1 });
        }

        if ((pathAndQuery.Equals("api/system/restart/status", StringComparison.OrdinalIgnoreCase) || pathAndQuery.Equals("api/v3/admin/system/restart", StringComparison.OrdinalIgnoreCase)) && request.Method == HttpMethod.Get)
        {
            return JsonResponse(new HostRestartStatusResponse { IsRestartScheduled = false, RestartCount = 1 });
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage JsonResponse<T>(T data)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(data)
        };
    }
}
