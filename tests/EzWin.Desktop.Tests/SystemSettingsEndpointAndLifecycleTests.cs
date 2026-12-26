using System.Net;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using Xunit;

namespace EzWin.Desktop.Tests;

[CollectionDefinition("Desktop endpoint environment", DisableParallelization = true)]
public class DesktopEndpointEnvironment { }

[Collection("Desktop endpoint environment")]
public class SystemSettingsEndpointAndLifecycleTests
{
    private const string SystemAdmin = "/api/v3/admin/system";
    private const string Settings = SystemAdmin + "/settings";
    private const string Startup = SystemAdmin + "/startup";
    private const string Firewall = SystemAdmin + "/firewall";
    private const string Restart = SystemAdmin + "/restart";
    private const string Logs = SystemAdmin + "/logs?lines=200";

    [Fact]
    public async Task ChangingListenPortAndRestartingReconnectsToTheNewRuntimeEndpoint()
    {
        var previous = new[] { "EZWIN_DATA_DIR", "EZWIN_HOST_URL", "EZWIN_PORT" }
            .ToDictionary(key => key, Environment.GetEnvironmentVariable);
        var root = Directory.CreateTempSubdirectory("ezwin-desktop-");
        try
        {
            Environment.SetEnvironmentVariable("EZWIN_DATA_DIR", root.FullName);
            Environment.SetEnvironmentVariable("EZWIN_HOST_URL", null);
            Environment.SetEnvironmentVariable("EZWIN_PORT", null);
            var config = Path.Combine(root.CreateSubdirectory("config").FullName, "host.json");
            var endpoint = Path.Combine(root.CreateSubdirectory("runtime").FullName, "host-endpoint.json");
            File.WriteAllText(config, """{"port":8271}""");
            using var host = new HostBoundary(address: null);
            AddSettings(host, 8271);
            host.Reply(HttpMethod.Put, Settings, """{"success":true,"requiresRestart":true,"configuredPort":8392,"configuredHost":"0.0.0.0"}""");
            host.Get(Restart, """{"isRestartScheduled":false}""");
            host.Route(HttpMethod.Post, Restart, _ =>
            {
                File.WriteAllText(endpoint, """{"port":8392}""");
                AddSettings(host, 8392);
                host.Route(HttpMethod.Get, "/api/v3/catalog", request => Task.FromResult(request.Uri.Port == 8392
                    ? HostBoundary.Json("""{"plugins":[{"id":"local.player","name":"Reconnected player"}]}""")
                    : HostBoundary.Json("{}", HttpStatusCode.ServiceUnavailable)));
                return Task.FromResult(HostBoundary.Json("""{"scheduled":true}"""));
            });
            using var window = new MainWindowViewModel(host.Client);
            await window.InitializeAsync();
            using var first = await host.ConnectionAsync();
            await first.Reading;
            await window.NavigateToAsync(DesktopNavigationPage.Settings);
            Assert.Equal(8271, Assert.Single(host.Requests(HttpMethod.Get, Settings)).Uri.Port);

            Assert.True(await window.Settings.UpdatePortSettingsAsync(8392));
            Assert.Single(host.Requests(HttpMethod.Put, Settings)).AssertJson("""{"host":"0.0.0.0","port":8392}""");
            Assert.True(window.Settings.RequiresRestart);
            Assert.Equal(8271, window.Settings.Port);

            await window.Settings.RestartHostAndReconnectAsync();
            Assert.Equal(8271, Assert.Single(host.Requests(HttpMethod.Post, Restart)).Uri.Port);
            Assert.Contains("127.0.0.1:8392", window.ConnectionStatusText);
            Assert.Equal("Reconnected player", Assert.Single(window.Dashboard.Cards).PluginName);
            Assert.Equal(8392, window.Settings.Port);
        }
        finally
        {
            foreach (var (key, value) in previous) Environment.SetEnvironmentVariable(key, value);
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LoginStartupReflectsTheHostConfirmationInEitherDirection()
    {
        using var host = new HostBoundary();
        var settings = new SystemSettingsViewModel(host.Client);
        host.Reply(HttpMethod.Post, Startup, """{"isEnabled":true}""");
        await settings.SetStartupAsync(true);
        Assert.True(settings.IsStartupEnabled);

        // A successful HTTP exchange must not be mistaken for a confirmed Windows settings change.
        await settings.SetStartupAsync(false);
        Assert.True(settings.IsStartupEnabled);
        Assert.Contains("未确认", settings.StatusMessage);

        host.Reply(HttpMethod.Post, Startup, """{"isEnabled":false}""");
        await settings.SetStartupAsync(false);
        Assert.False(settings.IsStartupEnabled);
        Assert.Collection(host.Requests(HttpMethod.Post, Startup),
            request => request.AssertJson("""{"enabled":true}"""),
            request => request.AssertJson("""{"enabled":false}"""),
            request => request.AssertJson("""{"enabled":false}"""));
    }

    [Fact]
    public async Task FirewallRequestsBothRulesForTheActivePortAndReportsElevationNeeded()
    {
        using var host = new HostBoundary();
        AddSettings(host, 8331);
        host.Reply(HttpMethod.Post, Firewall, """
            {"allSucceeded":false,"results":[{"ruleName":"mDNS","success":false,"requiresElevation":true}]}
            """);
        var settings = new SystemSettingsViewModel(host.Client);
        await settings.InitializeAsync();
        await settings.ConfigureFirewallAsync();

        Assert.Single(host.Requests(HttpMethod.Post, Firewall)).AssertJson("""{"port":8331,"configureTcp":true,"configureMdns":true}""");
        Assert.True(settings.RequiresElevation);
        Assert.Contains("管理员权限", settings.StatusMessage);

        host.Reply(HttpMethod.Post, Firewall, """{"allSucceeded":true,"results":[]}""");
        host.Get(Firewall + "?port=8331", """{"tcpRuleConfigured":true,"mdnsRuleConfigured":true}""");
        await settings.ConfigureFirewallAsync();
        Assert.False(settings.RequiresElevation);
        Assert.True(settings.TcpFirewallConfigured);
        Assert.True(settings.MdnsFirewallConfigured);
    }

    [Fact]
    public async Task RefreshingDiagnosticsReplacesTheOldLogWithTheLatestHostLog()
    {
        using var host = new HostBoundary();
        AddSettings(host, 8080);
        host.Get(Logs, """{"lines":["Host ready"],"totalCount":1}""");
        var settings = new SystemSettingsViewModel(host.Client);
        await settings.InitializeAsync();
        Assert.Equal("Host ready", settings.LogsContent);

        host.Get(Logs, """{"lines":["Plugin ready","Device connected"],"totalCount":2}""");
        await settings.RefreshLogsAsync();
        Assert.Equal($"Plugin ready{Environment.NewLine}Device connected", settings.LogsContent);
    }

    [Fact]
    public async Task ShutdownNotificationClosesTheWindowAndItsEventConnection()
    {
        using var host = new HostBoundary();
        using var window = new MainWindowViewModel(host.Client);
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.RequestClose += () => close.TrySetResult();
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        await stream.Reading;
        Assert.True(window.IsConnected);

        stream.Send("host.shutting_down", "{}");
        await close.Task.WaitAsync(HostBoundary.Deadline);
        await stream.Closed;
        Assert.False(window.IsConnected);
    }

    private static void AddSettings(HostBoundary host, int port)
    {
        host.Get(Settings, $$"""{"host":"0.0.0.0","port":{{port}},"configuredPort":{{port}}}""");
        host.Get(Startup, """{"isEnabled":false}""");
        host.Get(Firewall + $"?port={port}", "{}");
        host.Get(Logs, """{"lines":[],"totalCount":0}""");
    }
}
