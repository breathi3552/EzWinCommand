using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

internal sealed class TestHostFixture : IDisposable
{
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly IReadOnlyDictionary<string, string?>? _settings;
    private readonly Func<HttpContext, RequestDelegate, Task>? _transport;
    private WebApplicationFactory<Program> _factory = null!;
    public string TempDataRoot { get; } = Directory.CreateTempSubdirectory("EzWinHostTest_").FullName;
    public string TempPluginsDir => Path.Combine(TempDataRoot, "plugins");

    public TestHostFixture(IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null,
        Func<HttpContext, RequestDelegate, Task>? transport = null)
    {
        _settings = settings;
        _configureServices = configureServices;
        _transport = transport;
        Directory.CreateDirectory(TempPluginsDir);
        _factory = CreateFactory();
    }

    public void Restart()
    {
        Stop();
        _factory = CreateFactory();
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Plugins:DataDirectory"] = TempDataRoot,
                    ["Plugins:Directory"] = TempPluginsDir,
                    ["Hosting:EnableNativeTray"] = "false",
                    ["Hosting:SingleInstance"] = "false",
                    ["Hosting:EnableProcessRestart"] = "false",
                    ["Mdns:Enabled"] = "false"
                });
                if (_settings is not null) config.AddInMemoryCollection(_settings);
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new RequestTransport(_transport));
                _configureServices?.Invoke(services);
            });
        });

    // TestServer has no peer socket. Attach the address before entering the app;
    // no request-controlled header acts as a transport input.
    private static readonly AsyncLocal<IPAddress?> PeerAddress = new();

    private sealed class RequestTransport(Func<HttpContext, RequestDelegate, Task>? transport) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, run) =>
            {
                context.Connection.RemoteIpAddress = PeerAddress.Value;
                return transport == null ? run(context) : transport(context, run);
            });
            next(app);
        };
    }

    private sealed class PeerHandler(IPAddress address) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var previous = PeerAddress.Value;
            PeerAddress.Value = address;
            try { return base.SendAsync(request, cancellationToken); }
            finally { PeerAddress.Value = previous; }
        }
    }

    public HttpClient CreateLoopbackClient() => CreateClient(IPAddress.Loopback);

    public HttpClient CreateRemoteClient(string? bearerToken = null) => CreateClient(IPAddress.Parse("192.168.1.50"), bearerToken);

    private HttpClient CreateClient(IPAddress address, string? bearerToken = null)
    {
        _factory.Server.PreserveExecutionContext = true;
        var client = _factory.CreateDefaultClient(new PeerHandler(address));
        if (bearerToken is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }

    public string DeployPlugin(string pluginId, string? destination = null)
    {
        var assemblyName = pluginId switch
        {
            "sample.plugin-a" => "TestPluginA",
            "sample.plugin-b" => "TestPluginB",
            _ => throw new ArgumentOutOfRangeException(nameof(pluginId))
        };
        destination ??= Path.Combine(TempPluginsDir, pluginId);
        Directory.CreateDirectory(destination);
        File.Copy(Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll"), Path.Combine(destination, assemblyName + ".dll"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "packages", pluginId, "plugin.json"), Path.Combine(destination, "plugin.json"));
        return destination;
    }

    public void Dispose()
    {
        Stop();
        Directory.Delete(TempDataRoot, recursive: true);
    }

    private void Stop()
    {
        _factory.Dispose();
        // A collectible context's loader finalizer makes the mapped DLL reclaimable on Windows.
        if (OperatingSystem.IsWindows() && Directory.EnumerateFiles(TempDataRoot, "*.dll", SearchOption.AllDirectories).Any())
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}

internal static class HostHttp
{
    public static async Task<JsonNode> JsonAsync(this HttpResponseMessage response,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    public static Task<HttpResponseMessage> PluginCommandAsync(this HttpClient client, string plugin, string command,
        string? json = null, CancellationToken cancellationToken = default) =>
        client.PostAsync($"/api/v3/commands/{plugin}/{command}",
            json is null ? null : new StringContent(json, System.Text.Encoding.UTF8, "application/json"), cancellationToken);
}

internal sealed class HostEvents : IDisposable
{
    private readonly HttpResponseMessage _response;
    private readonly StreamReader _reader;
    public sealed record Frame(string Type, long? Revision, JsonNode Payload);

    private HostEvents(HttpResponseMessage response, Stream stream)
    {
        _response = response;
        _reader = new StreamReader(stream);
    }

    public static async Task<HostEvents> OpenAsync(HttpClient client, CancellationToken cancellationToken, long? since = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        if (since is not null) request.Headers.Add("Last-Event-ID", since.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            response.EnsureSuccessStatusCode();
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            return new HostEvents(response, await response.Content.ReadAsStreamAsync(cancellationToken));
        }
        catch { response.Dispose(); throw; }
    }

    public async Task<Frame?> ReadAsync(CancellationToken cancellationToken)
    {
        long? revision = null;
        string? type = null;
        string? data = null;
        while (await _reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.StartsWith("id: ")) revision = long.Parse(line.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
            else if (line.StartsWith("event: ")) type = line[7..];
            else if (line.StartsWith("data: ")) data = line[6..];
            else if (line.Length == 0 && type is not null && data is not null)
                return new Frame(type, revision, JsonNode.Parse(data)!);
        }
        return null;
    }

    public async Task<Frame> ReadUntilAsync(string type, CancellationToken cancellationToken)
    {
        while (await ReadAsync(cancellationToken) is { } frame)
            if (frame.Type == type) return frame;
        throw new EndOfStreamException($"SSE closed before the {type} event.");
    }

    public void Dispose()
    {
        _reader.Dispose();
        _response.Dispose();
    }
}
