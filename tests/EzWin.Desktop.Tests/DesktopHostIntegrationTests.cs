using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using EzWin.Desktop.Clients;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Desktop.Tests;

public class EzWinDesktopTestHostFixture : WebApplicationFactory<global::Program>
{
    public string PluginsDirectory { get; }
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinDesktopFixture_" + Guid.NewGuid().ToString("N"));

    public EzWinDesktopTestHostFixture()
    {
        PluginsDirectory = FindArtifactsDirectory();
    }

    private static string FindArtifactsDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var target = Path.Combine(current.FullName, "artifacts", "dev-plugins");
            if (Directory.Exists(target))
            {
                return target;
            }
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("Could not find 'artifacts/dev-plugins' directory.");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_tempDataDir);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Plugins:Directory"] = PluginsDirectory,
                ["Plugins:DataDirectory"] = _tempDataDir,
                ["Mdns:Enabled"] = "false",
                ["Hosting:SingleInstance"] = "false"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_tempDataDir))
        {
            try { Directory.Delete(_tempDataDir, true); } catch { }
        }
    }
}

public class DesktopHostIntegrationTests : IClassFixture<EzWinDesktopTestHostFixture>
{
    private readonly EzWinDesktopTestHostFixture _fixture;
    private readonly HttpClient _httpClient;
    private readonly EzWinHostClient _client;

    public DesktopHostIntegrationTests(EzWinDesktopTestHostFixture fixture)
    {
        _fixture = fixture;
        _httpClient = fixture.CreateClient();
        _client = new EzWinHostClient(_httpClient);
    }

    [Fact]
    public async Task GetIdentity_ReturnsServerIdentity()
    {
        var identity = await _client.GetIdentityAsync();
        Assert.NotNull(identity);
        Assert.NotEmpty(identity.ServerId);
        Assert.Equal("v3", identity.ProtocolVersion);
    }

    [Fact]
    public async Task GetCatalog_ReturnsPlugins()
    {
        var catalog = await _client.GetCatalogAsync();
        Assert.NotNull(catalog);
        Assert.Contains(catalog.Plugins, p => p.Id == "test.plugin-a");
    }

    [Fact]
    public async Task GetState_ReturnsGlobalSnapshot()
    {
        var state = await _client.GetStateAsync();
        Assert.NotNull(state);
        Assert.True(state.Revision >= 0);
    }

    [Fact]
    public async Task ExecuteCommand_ReturnsCommandResult()
    {
        var result = await _client.ExecuteCommandAsync("test.plugin-a", "echo", new { message = "hello desktop" });
        Assert.NotNull(result);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task AdminPlugins_AndSystemEndpoints_WorkEndToEnd()
    {
        var plugins = await _client.GetAdminPluginsAsync();
        Assert.NotNull(plugins);
        Assert.Contains(plugins.Plugins, p => p.Id == "test.plugin-a");

        var startup = await _client.GetStartupStatusAsync();
        Assert.NotNull(startup);

        var updatedStartup = await _client.SetStartupStatusAsync(!startup.IsEnabled);
        Assert.NotNull(updatedStartup);

        var firewall = await _client.GetFirewallStatusAsync();
        Assert.NotNull(firewall);

        var pairingRequests = await _client.GetPairingRequestsAsync();
        Assert.NotNull(pairingRequests);

        var devices = await _client.GetDevicesAsync();
        Assert.NotNull(devices);
    }
}
