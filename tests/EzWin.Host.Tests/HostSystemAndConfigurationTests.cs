using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class HostSystemAndConfigurationTests
{
    [Fact]
    public void OnlyOneHostCanHoldAUserSessionNameAndTheNextCanStartAfterExit()
    {
        var name = @"Local\EzWin.Host.Test." + Guid.NewGuid().ToString("N");
        using var running = new SingleInstanceGuard(name);
        using var duplicate = new SingleInstanceGuard(name);
        Assert.True(running.TryAcquire());
        Assert.False(duplicate.TryAcquire());
        running.Release();
        Assert.True(duplicate.TryAcquire());
    }

    [Theory]
    [InlineData("--host 127.0.0.1 --port 9090")]
    [InlineData("--host=127.0.0.1 --port=9090")]
    public void ExplicitLaunchArgumentsOverrideSavedConfiguration(string arguments)
    {
        using var host = new TestHostFixture();
        var config = Path.Combine(host.TempDataRoot, "host.json");
        File.WriteAllText(config, """{"host":"192.168.1.100","port":8182}""");
        var resolved = HostConfigurationResolver.Resolve(arguments.Split(' '), configFilePath: config);
        Assert.Equal(("127.0.0.1", 9090), (resolved.Host, resolved.Port));
    }

    [Fact]
    public async Task LocalPortChangesAreValidatedAndPersistSeparatelyFromTheLivePort()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        const string path = "/api/system/settings";
        var current = (await desktop.GetFromJsonAsync<JsonNode>(path))!["port"]!.GetValue<int>();
        var newPort = current == 29173 ? 29174 : 29173;
        using var saved = await desktop.PutAsJsonAsync(path, new { host = "127.0.0.1", port = newPort });
        Assert.True((await saved.JsonAsync())["requiresRestart"]!.GetValue<bool>());
        using var invalid = await desktop.PutAsJsonAsync(path, new { port = 65536 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var live = (await desktop.GetFromJsonAsync<JsonNode>(path))!;
        Assert.Equal(current, live["port"]!.GetValue<int>());
        Assert.Equal(newPort, live["configuredPort"]!.GetValue<int>());
        host.Restart();
        using var after = host.CreateLoopbackClient();
        var restored = (await after.GetFromJsonAsync<JsonNode>(path))!;
        Assert.Equal(newPort, restored["configuredPort"]!.GetValue<int>());
    }

    [Fact]
    public async Task AnonymousLanClientCanReadPublicHealthAndVerifyServerIdentity()
    {
        using var host = new TestHostFixture();
        using var remote = host.CreateRemoteClient();
        var ping = (await remote.GetFromJsonAsync<JsonNode>("/ping"))!;
        var identity = (await remote.GetFromJsonAsync<JsonNode>("/api/v3/identity"))!;
        Assert.Equal("ok", ping["status"]!.GetValue<string>());
        Assert.True(Guid.TryParse(identity["serverId"]!.GetValue<string>(), out _));
        Assert.Equal(identity["serverId"]!.GetValue<string>(), ping["serverId"]!.GetValue<string>());
        Assert.Equal("v3", identity["protocolVersion"]!.GetValue<string>());
        Assert.Equal(identity["port"]!.GetValue<int>(), ping["port"]!.GetValue<int>());
        Assert.InRange(identity["port"]!.GetValue<int>(), 1, 65535);
    }

    [Fact]
    public async Task StartupToggleRegistersOnlyTheCurrentAppInTheUserRunKey()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var registry = new UserRegistry();
        registry.SetValue(run, "EzWinCommand-server", "legacy.exe");
        using var host = new TestHostFixture(configureServices: services => services.AddSingleton<IRegistryAccessor>(registry));
        using var desktop = host.CreateLoopbackClient();
        const string path = "/api/v3/admin/system/startup";
        using var enable = await desktop.PostAsJsonAsync(path, new { enabled = true });
        Assert.True((await enable.JsonAsync())["isEnabled"]!.GetValue<bool>());
        var command = registry.GetValue(run, "EzWinCommand");
        Assert.NotNull(command);
        Assert.EndsWith(".exe\"", command.Split(" --background")[0]);
        Assert.DoesNotContain("dotnet.exe", command, StringComparison.OrdinalIgnoreCase);
        Assert.False(registry.ValueExists(run, "EzWinCommand-server"));

        using var disable = await desktop.PostAsJsonAsync(path, new { enabled = false });
        disable.EnsureSuccessStatusCode();
        Assert.False((await desktop.GetFromJsonAsync<JsonNode>(path))!["isEnabled"]!.GetValue<bool>());
        Assert.False(registry.ValueExists(run, "EzWinCommand"));
    }

    [Fact]
    public async Task FirewallGrantsInboundAccessOnlyToThePrivateLocalSubnetAndReportsElevation()
    {
        var windows = new Netsh();
        using var host = new TestHostFixture(configureServices: services => services.AddSingleton<IProcessRunner>(windows));
        using var desktop = host.CreateLoopbackClient();
        using var response = await desktop.PostAsJsonAsync("/api/v3/admin/system/firewall",
            new { configureTcp = true, configureMdns = true, port = 29173 });
        var result = await response.JsonAsync();
        var additions = windows.Additions;
        Assert.Equal(2, additions.Count);
        Assert.Contains(additions, rule => rule.Contains("protocol=TCP localport=29173"));
        Assert.Contains(additions, rule => rule.Contains("protocol=UDP localport=5353"));
        Assert.All(additions, rule =>
        {
            Assert.Contains("dir=in action=allow", rule);
            Assert.Contains("profile=private remoteip=localsubnet", rule);
        });
        var results = result["results"]!.AsArray();
        Assert.Contains(results, rule => rule!["success"]!.GetValue<bool>());
        var inaccessible = Assert.Single(results, rule => !rule!["success"]!.GetValue<bool>());
        Assert.True(inaccessible!["requiresElevation"]!.GetValue<bool>());
    }

    [Fact]
    public async Task DiagnosticLogEndpointReturnsOnlyTheRequestedTail()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        var path = Path.Combine(host.TempDataRoot, "logs", "host.log");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllLinesAsync(path, ["old startup", "plugin ready", "last failure"]);
        var result = await desktop.GetFromJsonAsync<JsonNode>("/api/system/logs?lines=2");
        Assert.Equal(new[] { "plugin ready", "last failure" }, result!["lines"]!.AsArray().Select(line => line!.GetValue<string>()));
    }

    private sealed class UserRegistry : IRegistryAccessor
    {
        private readonly Dictionary<(string Path, string Name), string> _values = new();
        public string? GetValue(string subKey, string valueName) => _values.GetValueOrDefault((subKey, valueName));
        public void SetValue(string subKey, string valueName, string value) => _values[(subKey, valueName)] = value;
        public void DeleteValue(string subKey, string valueName) => _values.Remove((subKey, valueName));
        public bool ValueExists(string subKey, string valueName) => GetValue(subKey, valueName) is not null;
    }

    private sealed class Netsh : IProcessRunner
    {
        public List<string> Additions { get; } = [];

        public Task<ProcessRunResult> RunAsync(string fileName, string arguments, CancellationToken ct = default)
        {
            if (fileName != "netsh") return Task.FromResult(new ProcessRunResult(2, "", "Unknown command"));
            if (!arguments.StartsWith("advfirewall firewall add rule ")) return Task.FromResult(new ProcessRunResult(0, "", ""));
            Additions.Add(arguments);
            return Task.FromResult(arguments.Contains("protocol=UDP")
                ? new ProcessRunResult(740, "", "Operation requires elevation")
                : new ProcessRunResult(0, "", ""));
        }
    }
}
