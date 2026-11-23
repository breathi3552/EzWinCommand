using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Plugins;
using EzWin.Host.State;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginLifecycleAndPackageScanTests
{
    private static TestHostFixture CreateFixtureWithPlugins()
    {
        var fixture = new TestHostFixture();
        fixture.DeployPlugin("test.plugin-a");
        fixture.DeployPlugin("test.plugin-b");

        var pluginManager = fixture.Factory.Services.GetRequiredService<PluginManager>();
        pluginManager.StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        return fixture;
    }

    [Fact]
    public void PluginPackageScanner_PreStartupMaintenance_PromotesStagingAndDeletesPendingDelete()
    {
        // D-002: Staging promotion and .pending-delete cleanup before loading DLLs
        var tempDir = Path.Combine(Path.GetTempPath(), "EzWinScanTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // 1. Prepare a .staging directory
            var mainDir = Path.Combine(tempDir, "sample-plugin");
            var stagingDir = Path.Combine(tempDir, "sample-plugin.staging");
            Directory.CreateDirectory(mainDir);
            File.WriteAllText(Path.Combine(mainDir, "old.dll"), "v1");

            Directory.CreateDirectory(stagingDir);
            File.WriteAllText(Path.Combine(stagingDir, "new.dll"), "v2");

            // 2. Prepare a .pending-delete directory
            var deleteDir = Path.Combine(tempDir, "dead-plugin");
            Directory.CreateDirectory(deleteDir);
            File.WriteAllText(Path.Combine(deleteDir, ".pending-delete"), "delete-me");

            // Act: Run pre-startup maintenance
            PluginPackageScanner.ApplyPreStartupMaintenance(tempDir);

            // Assert: staging promoted to mainDir
            Assert.False(Directory.Exists(stagingDir), "Staging directory must be promoted.");
            Assert.True(Directory.Exists(mainDir));
            Assert.True(File.Exists(Path.Combine(mainDir, "new.dll")));
            Assert.False(File.Exists(Path.Combine(mainDir, "old.dll")));

            // Assert: pending-delete directory removed
            Assert.False(Directory.Exists(deleteDir), "Directory marked with .pending-delete must be deleted.");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task BundledPlugins_CannotBeUninstalled_Returns400BadRequest()
    {
        // D-002, S-002: Official bundled plugins cannot be uninstalled
        using var fixture = new TestHostFixture();
        // Deploy bundled plugin with isBundled: true
        fixture.DeployPlugin("ezwin.media-playback");

        var pluginManager = fixture.Factory.Services.GetRequiredService<PluginManager>();
        var manifest = new PluginManifest
        {
            Id = "ezwin.media-playback",
            Name = "Media Playback",
            Version = "1.0.0",
            EntryAssembly = "EzWin.Plugin.MediaPlayback.dll"
        };
        var bundledDir = Path.Combine(fixture.TempPluginsDir, "ezwin.media-playback");
        await pluginManager.LoadAndInitializePluginAsync(bundledDir, manifest, isDisabled: false, isBundled: true, CancellationToken.None);

        using var client = fixture.CreateLoopbackClient();
        var uninstallRes = await client.PostAsync("/api/v3/admin/plugins/ezwin.media-playback/uninstall", null);

        Assert.Equal(HttpStatusCode.BadRequest, uninstallRes.StatusCode);
        Assert.False(File.Exists(Path.Combine(bundledDir, ".pending-delete")),
            "Bundled plugin must not generate .pending-delete marker.");
    }

    [Fact]
    public async Task ExternalPlugin_CanBeUninstalled_SetsPendingDelete()
    {
        // D-002: External plugin uninstall stops plugin, marks .pending-delete
        using var fixture = CreateFixtureWithPlugins();
        using var client = fixture.CreateLoopbackClient();

        var res = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/uninstall", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var pluginDir = Path.Combine(fixture.TempPluginsDir, "test.plugin-a");
        var pendingDeleteFile = Path.Combine(pluginDir, ".pending-delete");
        Assert.True(File.Exists(pendingDeleteFile), "External plugin must have .pending-delete marker created.");
    }

    [Fact]
    public async Task PluginDisableAndEnable_LifecycleAndCatalogRefresh()
    {
        // PLUG-07, D-002, HOST-11: Disabling stops plugin and hides from catalog; enabling restores it
        using var fixture = CreateFixtureWithPlugins();
        using var client = fixture.CreateLoopbackClient();

        // 1. Initial catalog includes test.plugin-a
        var catRes1 = await client.GetAsync("/api/v3/catalog");
        var catJson1 = await catRes1.Content.ReadAsStringAsync();
        Assert.Contains("test.plugin-a", catJson1);

        // 2. Disable plugin
        var disableRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/disable", null);
        Assert.Equal(HttpStatusCode.OK, disableRes.StatusCode);

        // Catalog now hides disabled plugin
        var catRes2 = await client.GetAsync("/api/v3/catalog");
        var catJson2 = await catRes2.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test.plugin-a", catJson2);
        // 3. Re-enable plugin
        var enableRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/enable", null);
        Assert.Equal(HttpStatusCode.OK, enableRes.StatusCode);

        // Catalog shows plugin again
        var catRes3 = await client.GetAsync("/api/v3/catalog");
        var catJson3 = await catRes3.Content.ReadAsStringAsync();
        Assert.Contains("test.plugin-a", catJson3);
    }

    [Fact]
    [Trait("Conformance", "Gap")]
    public async Task DisabledPlugin_ExecutingCommand_ReturnsPluginDisabled400()
    {
        // Table 2 (BEHAVIOR-SPEC.md): PLUGIN_DISABLED -> HTTP 400 Bad Request
        using var fixture = CreateFixtureWithPlugins();
        using var client = fixture.CreateLoopbackClient();

        await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/disable", null);

        // Attempting to execute command on disabled plugin must return 400 (PLUGIN_DISABLED)
        var cmdRes = await client.PostAsync("/api/v3/commands/test.plugin-a/echo",
            new StringContent("{\"message\":\"test\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, cmdRes.StatusCode);
    }

    [Fact]
    public async Task PluginConfiguration_SchemaValidationAndHotUpdate()
    {
        // D-001, D-002: Read config, validate against ConfigSchema on update, notify plugin
        using var fixture = CreateFixtureWithPlugins();
        using var client = fixture.CreateLoopbackClient();

        // 1. Read initial config
        var getRes = await client.GetAsync("/api/v3/admin/plugins/test.plugin-a/config");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);

        // 2. Update with invalid config (missing required 'serverUrl') -> 400 Bad Request
        var invalidConfig = new { intervalSeconds = 5 };
        var invalidContent = new StringContent(JsonSerializer.Serialize(invalidConfig), Encoding.UTF8, "application/json");
        var putInvalidRes = await client.PutAsync("/api/v3/admin/plugins/test.plugin-a/config", invalidContent);
        Assert.Equal(HttpStatusCode.BadRequest, putInvalidRes.StatusCode);

        // 3. Update with valid config -> 200 OK
        var validConfig = new { serverUrl = "https://example.com/api", intervalSeconds = 10 };
        var validContent = new StringContent(JsonSerializer.Serialize(validConfig), Encoding.UTF8, "application/json");
        var putValidRes = await client.PutAsync("/api/v3/admin/plugins/test.plugin-a/config", validContent);
        Assert.Equal(HttpStatusCode.OK, putValidRes.StatusCode);

        // Verify config updated
        var getUpdatedRes = await client.GetAsync("/api/v3/admin/plugins/test.plugin-a/config");
        var updatedJson = await getUpdatedRes.Content.ReadAsStringAsync();
        Assert.Contains("https://example.com/api", updatedJson);
    }

    [Fact]
    public async Task FaultIsolation_CorruptedPluginDoesNotCrashHostOrOtherPlugins()
    {
        // D-001, D-002: Single plugin failure leaves other plugins and host fully operational
        using var fixture = CreateFixtureWithPlugins();
        var pluginManager = fixture.Factory.Services.GetRequiredService<PluginManager>();

        // Place a plugin with plugin.json pointing to non-existent DLL
        var badDir = Path.Combine(fixture.TempPluginsDir, "corrupted.plugin");
        Directory.CreateDirectory(badDir);
        var badManifest = new
        {
            id = "corrupted.plugin",
            name = "Corrupted Plugin",
            version = "1.0.0",
            entryAssembly = "NonExistentAssembly.dll"
        };
        File.WriteAllText(Path.Combine(badDir, "plugin.json"), JsonSerializer.Serialize(badManifest));

        // Act: StartAsync should not crash
        await pluginManager.StartAsync(CancellationToken.None);
        using var client = fixture.CreateLoopbackClient();

        // Host is alive
        var pingRes = await client.GetAsync("/ping");
        Assert.Equal(HttpStatusCode.OK, pingRes.StatusCode);

        // Other plugins are still functioning normally
        var cmdRes = await client.PostAsync("/api/v3/commands/test.plugin-b/add",
            new StringContent("{\"a\":10,\"b\":5}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, cmdRes.StatusCode);

        // Corrupted plugin status is Faulted in admin list
        var adminPluginsRes = await client.GetAsync("/api/v3/admin/plugins");
        var adminJson = await adminPluginsRes.Content.ReadAsStringAsync();
        Assert.Contains("Faulted", adminJson);
    }
}
