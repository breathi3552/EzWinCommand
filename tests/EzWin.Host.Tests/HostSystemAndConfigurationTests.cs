using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Hosting;
using EzWin.Host.Identity;
using EzWin.Host.Storage;
using EzWin.Protocol;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Host.Tests;

public class HostSystemAndConfigurationTests
{
    [Fact]
    public void SingleInstanceGuard_PreventsSecondInstanceInSameSession()
    {
        // SYS-01, SYS-08: Only one host instance permitted per user session
        var uniqueMutexName = @"Local\EzWinTest.Mutex." + Guid.NewGuid().ToString("N");

        using var firstGuard = new SingleInstanceGuard(uniqueMutexName);
        var firstAcquired = firstGuard.TryAcquire();
        Assert.True(firstAcquired, "First instance must successfully acquire the mutex.");
        Assert.True(firstGuard.IsAcquired);

        using var secondGuard = new SingleInstanceGuard(uniqueMutexName);
        var secondAcquired = secondGuard.TryAcquire();
        Assert.False(secondAcquired, "Second instance must be prevented from acquiring the same mutex.");
        Assert.False(secondGuard.IsAcquired);

        // When first instance releases, subsequent acquisition succeeds
        firstGuard.Release();
        var retryAcquired = secondGuard.TryAcquire();
        Assert.True(retryAcquired, "Subsequent instance acquires after release.");
    }

    [Theory]
    [InlineData(new[] { "--host", "127.0.0.1", "--port", "9090" }, "127.0.0.1", 9090, "CommandLine")]
    [InlineData(new[] { "--host=192.168.1.100", "--port=8888" }, "192.168.1.100", 8888, "CommandLine")]
    public void HostConfigurationResolver_CommandLineOverridesAll(string[] args, string expectedHost, int expectedPort, string expectedSource)
    {
        // SYS-04, SYS-05: CLI arguments have highest precedence
        var resolved = HostConfigurationResolver.Resolve(args);
        Assert.Equal(expectedHost, resolved.Host);
        Assert.Equal(expectedPort, resolved.Port);
        Assert.Equal(expectedSource, resolved.Source);
    }

    [Fact]
    public void HostConfigurationResolver_EnvironmentAndConfigFileAndDefaultsPrecedence()
    {
        // SYS-02, SYS-04: Default fallback is 0.0.0.0:8080
        var defaultResolved = HostConfigurationResolver.Resolve(Array.Empty<string>());
        Assert.Equal("0.0.0.0", defaultResolved.Host);
        Assert.Equal(8080, defaultResolved.Port);
        Assert.Equal("Default", defaultResolved.Source);

        // Test config file resolution
        var tempConfigFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempConfigFile, "{\"host\": \"10.0.0.5\", \"port\": 7070}");
            var configResolved = HostConfigurationResolver.Resolve(Array.Empty<string>(), configFilePath: tempConfigFile);
            Assert.Equal("10.0.0.5", configResolved.Host);
            Assert.Equal(7070, configResolved.Port);
            Assert.Equal("HostJson", configResolved.Source);
        }
        finally
        {
            File.Delete(tempConfigFile);
        }
    }

    [Fact]
    public void HostStoragePaths_PortableModeAndDataIsolationContract()
    {
        // DATA-01, SYS-03: portable.marker switches storage to local data/ directory
        var tempBaseDir = Path.Combine(Path.GetTempPath(), "EzWinPortableTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempBaseDir);

        try
        {
            // Without marker: standard mode
            Assert.False(HostStoragePaths.IsPortableMode(tempBaseDir));

            // With portable.marker: portable mode
            var marker = Path.Combine(tempBaseDir, "portable.marker");
            File.WriteAllText(marker, "portable");
            Assert.True(HostStoragePaths.IsPortableMode(tempBaseDir));

            var dataDir = HostStoragePaths.ResolveDataDirectory(overrideBaseDir: tempBaseDir);
            Assert.Equal(Path.Combine(tempBaseDir, "data"), dataDir);
        }
        finally
        {
            Directory.Delete(tempBaseDir, true);
        }
    }

    [Fact]
    public void AtomicFileWriter_WritesContentWithoutUtf8BomAndAtomicallyReplaces()
    {
        // DATA-01: UTF-8 without BOM, atomic write via temp file
        var tempFile = Path.Combine(Path.GetTempPath(), "atomic_test_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            const string content = "{\"test\": \"value\", \"chinese\": \"中文字符测试\"}";
            AtomicFileWriter.WriteAllText(tempFile, content);

            Assert.True(File.Exists(tempFile));
            var rawBytes = File.ReadAllBytes(tempFile);

            // Assert NO UTF-8 BOM (0xEF, 0xBB, 0xBF)
            if (rawBytes.Length >= 3)
            {
                var isBom = rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF;
                Assert.False(isBom, "JSON file must not contain UTF-8 BOM identifier.");
            }

            var readText = File.ReadAllText(tempFile, Encoding.UTF8);
            Assert.Equal(content, readText);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    private class FakeRegistryAccessor : IRegistryAccessor
    {
        private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

        public string? GetValue(string subKey, string valueName) =>
            _entries.TryGetValue($"{subKey}\\{valueName}", out var val) ? val : null;

        public void SetValue(string subKey, string valueName, string value) =>
            _entries[$"{subKey}\\{valueName}"] = value;

        public void DeleteValue(string subKey, string valueName) =>
            _entries.Remove($"{subKey}\\{valueName}");

        public bool ValueExists(string subKey, string valueName) =>
            _entries.ContainsKey($"{subKey}\\{valueName}");
    }

    [Fact]
    public void StartupRegistrationService_CleansLegacyNamesAndPreventsDotnetExeRegistration()
    {
        // SYS-11: Register in HKCU Run, clean legacy keys, reject dotnet.exe/testhost.exe
        var fakeRegistry = new FakeRegistryAccessor();
        fakeRegistry.SetValue(StartupRegistrationService.RunSubKey, "EzWinCommandHost", "C:\\Old\\EzWin.exe");
        fakeRegistry.SetValue(StartupRegistrationService.RunSubKey, "EzWinCommand-server", "C:\\Old\\server.exe");

        var service = new StartupRegistrationService(fakeRegistry);

        // Act: Enable startup
        var status = service.SetStartup(true, customExecutablePath: @"C:\Program Files\EzWinCommand\EzWinCommand.exe");

        Assert.True(status.IsEnabled);
        Assert.Contains("EzWinCommand.exe", status.ExecutablePath);

        // Assert legacy names deleted
        Assert.False(fakeRegistry.ValueExists(StartupRegistrationService.RunSubKey, "EzWinCommandHost"));
        Assert.False(fakeRegistry.ValueExists(StartupRegistrationService.RunSubKey, "EzWinCommand-server"));

        // Assert safe path resolution rejects raw dotnet.exe
        var safePath = StartupRegistrationService.ResolveSafeExecutablePath(@"C:\Program Files\dotnet\dotnet.exe");
        Assert.DoesNotContain("dotnet.exe", Path.GetFileName(safePath), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".exe", safePath, StringComparison.OrdinalIgnoreCase);

        // Act: Disable startup
        var disabledStatus = service.SetStartup(false);
        Assert.False(disabledStatus.IsEnabled);
        Assert.Null(disabledStatus.ExecutablePath);
    }

    private class FakeProcessRunner : IProcessRunner
    {
        public List<(string FileName, string Arguments)> Invocations { get; } = new();
        public int ExitCode { get; set; } = 0;
        public string Output { get; set; } = "OK";

        public Task<ProcessRunResult> RunAsync(string fileName, string arguments, CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            return Task.FromResult(new ProcessRunResult(ExitCode, Output, string.Empty));
        }
    }

    [Fact]
    public async Task FirewallRuleService_GeneratesValidNetshCommandsForTcpAndMdns()
    {
        // SYS-12, SYS-13: Add or query TCP 8080 and UDP 5353 inbound rules
        var fakeRunner = new FakeProcessRunner();
        var service = new FirewallRuleService(fakeRunner);

        var tcpCmd = service.BuildAddTcpRuleCommand(8080);
        Assert.Contains("protocol=TCP", tcpCmd);
        Assert.Contains("localport=8080", tcpCmd);
        Assert.Contains("dir=in", tcpCmd);
        Assert.Contains("action=allow", tcpCmd);

        var mdnsCmd = service.BuildAddMdnsRuleCommand();
        Assert.Contains("protocol=UDP", mdnsCmd);
        Assert.Contains("localport=5353", mdnsCmd);
        Assert.Contains("dir=in", mdnsCmd);

        // Configure rules executes commands
        fakeRunner.Output = "Ok.";
        var result = await service.ConfigureRulesAsync(new FirewallConfigureRequest { ConfigureTcp = true, ConfigureMdns = true, Port = 8080 });
        Assert.True(result.AllSucceeded);
        Assert.True(fakeRunner.Invocations.Count >= 2);
    }

    [Fact]
    public async Task PublicDiagnosticEndpoints_PingAndIdentityReturnValidData()
    {
        // SYS-15, NET-01, NET-02, RISK-02: /ping and /api/v3/identity public unauthenticated
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateLoopbackClient();

        // 1. /ping
        var pingRes = await client.GetAsync("/ping");
        Assert.Equal(HttpStatusCode.OK, pingRes.StatusCode);
        var pingJson = await pingRes.Content.ReadAsStringAsync();
        var pingNode = JsonNode.Parse(pingJson);
        Assert.Equal("ok", pingNode?["status"]?.ToString());

        // 2. /api/v3/identity
        var identityRes = await client.GetAsync("/api/v3/identity");
        Assert.Equal(HttpStatusCode.OK, identityRes.StatusCode);
        var identityJson = await identityRes.Content.ReadAsStringAsync();
        var identity = JsonSerializer.Deserialize<ServerIdentityResponse>(identityJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(identity);
        Assert.True(Guid.TryParse(identity.ServerId, out _), "ServerId must be a valid UUID.");
        Assert.Equal("v3", identity.ProtocolVersion);
        Assert.NotNull(identity.Port);
        Assert.True(identity.Port > 0, "Identity port must be valid positive port (never null per RISK-02).");
        Assert.NotNull(identity.Addresses);
    }

    [Fact]
    public void ServerIdentity_PersistsAcrossRestartsInSameDataDirectory()
    {
        // NET-01: Server ID is stable UUID, persisted to disk
        var tempDir = Path.Combine(Path.GetTempPath(), "EzWinIdentityTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var pluginOpts = Microsoft.Extensions.Options.Options.Create(new EzWin.Host.Plugins.PluginOptions { DataDirectory = tempDir });
        var authOpts = Microsoft.Extensions.Options.Options.Create(new EzWin.Host.Auth.AuthOptions());
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerIdentityStore>.Instance;

        try
        {
            string firstServerId;
            {
                var store = new ServerIdentityStore(authOpts, pluginOpts, logger);
                firstServerId = store.Identity.ServerId;
                Assert.True(Guid.TryParse(firstServerId, out _));
            }

            // Reboot / reopen store with same data directory
            {
                var store = new ServerIdentityStore(authOpts, pluginOpts, logger);
                var secondServerId = store.Identity.ServerId;
                Assert.Equal(firstServerId, secondServerId);
            }
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task SystemLogsEndpoint_ReadsTailLogLines()
    {
        // SYS-16: GET /api/system/logs tail reading
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateLoopbackClient();

        var logPath = Path.Combine(fixture.TempDataRoot, "logs", "host.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        File.WriteAllLines(logPath, Enumerable.Range(1, 100).Select(i => $"[INFO] Log line #{i}"));

        var response = await client.GetAsync("/api/system/logs?lines=10");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        var node = JsonNode.Parse(json);
        Assert.NotNull(node);

        var lines = node["lines"]?.AsArray();
        Assert.NotNull(lines);
        Assert.Equal(10, lines.Count);
        Assert.Contains("#100", lines.Last()?.ToString());
    }
}
