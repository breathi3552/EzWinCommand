using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Host.Tests;

public class TestHostEnvironment : IDisposable
{
    public string RootDir { get; }
    public string PluginsDir { get; }
    public string DataDir { get; }
    public string ConfigDir { get; }

    public TestHostEnvironment()
    {
        RootDir = Path.Combine(Path.GetTempPath(), "EzWinTests_" + Guid.NewGuid().ToString("N"));
        PluginsDir = Path.Combine(RootDir, "plugins");
        DataDir = Path.Combine(RootDir, "data");
        ConfigDir = Path.Combine(DataDir, "config");

        Directory.CreateDirectory(PluginsDir);
        Directory.CreateDirectory(ConfigDir);

        // Copy dev-plugins to test plugins directory
        var devPluginsDir = FindArtifactsDirectory();
        foreach (var dir in Directory.GetDirectories(devPluginsDir))
        {
            var dirName = Path.GetFileName(dir);
            var targetDir = Path.Combine(PluginsDir, dirName);
            CopyDirectory(dir, targetDir);
        }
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

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
        }
    }

    public WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Plugins:Directory"] = PluginsDir,
                    ["Plugins:DataDirectory"] = DataDir
                });
            });
        });
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDir))
            {
                Directory.Delete(RootDir, true);
            }
        }
        catch
        {
            // Best effort cleanup in tests
        }
    }
}

public class PluginLifecycleTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public PluginLifecycleTests()
    {
        _env = new TestHostEnvironment();
    }

    public void Dispose()
    {
        _env.Dispose();
    }

    [Fact]
    public async Task AdminPlugins_GetAndDisableAndEnable_UpdatesCatalogAndStateAndPersistsHostConfig()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();

        // 1. GET /api/v3/admin/plugins - verify test plugins are Ready
        var listRes = await client.GetAsync("/api/v3/admin/plugins");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var pluginsList = await listRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
        Assert.NotNull(pluginsList);
        Assert.Contains(pluginsList.Plugins, p => p.Id == "test.plugin-a" && p.Status == "Ready" && p.IsEnabled);
        Assert.Contains(pluginsList.Plugins, p => p.Id == "test.plugin-b" && p.Status == "Ready" && p.IsEnabled);

        // Verify initial state snapshot contains test.plugin-a
        var stateRes = await client.GetAsync("/api/v3/state");
        var state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.True(state.States.ContainsKey("test.plugin-a"));

        // 2. Disable test.plugin-a
        var disableRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/disable", null);
        Assert.Equal(HttpStatusCode.OK, disableRes.StatusCode);
        var disableDto = await disableRes.Content.ReadFromJsonAsync<PluginLifecycleResponse>();
        Assert.NotNull(disableDto);
        Assert.Equal("test.plugin-a", disableDto.PluginId);
        Assert.Equal("Disabled", disableDto.Status);
        Assert.False(disableDto.IsEnabled);

        // 3. Verify admin list reflects Disabled status
        listRes = await client.GetAsync("/api/v3/admin/plugins");
        pluginsList = await listRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
        Assert.NotNull(pluginsList);
        var disabledPlugin = pluginsList.Plugins.First(p => p.Id == "test.plugin-a");
        Assert.Equal("Disabled", disabledPlugin.Status);
        Assert.False(disabledPlugin.IsEnabled);

        // 4. Verify public catalog removes test.plugin-a
        var catalogRes = await client.GetAsync("/api/v3/catalog");
        var catalog = await catalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);
        Assert.DoesNotContain(catalog.Plugins, p => p.Id == "test.plugin-a");

        // 5. Verify state snapshot removes test.plugin-a
        stateRes = await client.GetAsync("/api/v3/state");
        state = await stateRes.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(state);
        Assert.False(state.States.ContainsKey("test.plugin-a"));

        // 6. Verify command invocation to disabled plugin fails with 404 (or 403)
        var cmdRes = await client.PostAsync("/api/v3/commands/test.plugin-a/echo", JsonContent.Create(new { message = "hello" }));
        Assert.True(cmdRes.StatusCode == HttpStatusCode.NotFound || cmdRes.StatusCode == HttpStatusCode.Forbidden);

        // 7. Verify data/config/host.json was written and contains test.plugin-a in disabledPlugins
        var hostConfigFile = Path.Combine(_env.ConfigDir, "host.json");
        Assert.True(File.Exists(hostConfigFile));
        var hostConfigJson = File.ReadAllText(hostConfigFile);
        var hostConfig = JsonSerializer.Deserialize<HostConfigDto>(hostConfigJson);
        Assert.NotNull(hostConfig);
        Assert.Contains("test.plugin-a", hostConfig.DisabledPlugins);

        // 8. Re-enable test.plugin-a
        var enableRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/enable", null);
        Assert.Equal(HttpStatusCode.OK, enableRes.StatusCode);
        var enableDto = await enableRes.Content.ReadFromJsonAsync<PluginLifecycleResponse>();
        Assert.NotNull(enableDto);
        Assert.Equal("Ready", enableDto.Status);
        Assert.True(enableDto.IsEnabled);

        // 9. Verify catalog and state restored
        catalogRes = await client.GetAsync("/api/v3/catalog");
        catalog = await catalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);
        Assert.Contains(catalog.Plugins, p => p.Id == "test.plugin-a");

        hostConfigJson = File.ReadAllText(hostConfigFile);
        hostConfig = JsonSerializer.Deserialize<HostConfigDto>(hostConfigJson);
        Assert.NotNull(hostConfig);
        Assert.DoesNotContain("test.plugin-a", hostConfig.DisabledPlugins);
    }

    [Fact]
    public async Task HostStartup_WithDisabledPluginsInHostConfig_StartsPluginInDisabledState()
    {
        // 1. Manually write host.json with test.plugin-b disabled
        var hostConfigFile = Path.Combine(_env.ConfigDir, "host.json");
        var initialConfig = new HostConfigDto
        {
            DisabledPlugins = new List<string> { "test.plugin-b" }
        };
        File.WriteAllText(hostConfigFile, JsonSerializer.Serialize(initialConfig));

        // 2. Start host
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();

        // 3. Verify admin plugins shows test.plugin-b as Disabled
        var listRes = await client.GetAsync("/api/v3/admin/plugins");
        var pluginsList = await listRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
        Assert.NotNull(pluginsList);
        var pluginB = pluginsList.Plugins.First(p => p.Id == "test.plugin-b");
        Assert.Equal("Disabled", pluginB.Status);
        Assert.False(pluginB.IsEnabled);

        // 4. Verify catalog does not have test.plugin-b
        var catalogRes = await client.GetAsync("/api/v3/catalog");
        var catalog = await catalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);
        Assert.DoesNotContain(catalog.Plugins, p => p.Id == "test.plugin-b");
        Assert.Contains(catalog.Plugins, p => p.Id == "test.plugin-a");
    }
}
