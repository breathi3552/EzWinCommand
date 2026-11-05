using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Host.Execution;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;
using EzWin.Host.Storage;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EzWin.Host.Tests;

public class BundledPluginsDualDirectoryScanTests : IDisposable
{
    private readonly string _tempUserPluginsDir;
    private readonly string _tempDataDir;

    public BundledPluginsDualDirectoryScanTests()
    {
        _tempUserPluginsDir = Path.Combine(Path.GetTempPath(), "EzWin_UserPlugins_" + Guid.NewGuid().ToString("N"));
        _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWin_Data_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempUserPluginsDir);
        Directory.CreateDirectory(_tempDataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempUserPluginsDir))
        {
            try { Directory.Delete(_tempUserPluginsDir, true); } catch { }
        }
        if (Directory.Exists(_tempDataDir))
        {
            try { Directory.Delete(_tempDataDir, true); } catch { }
        }
    }

    private static string FindBundledArtifactsDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var target = Path.Combine(current.FullName, "artifacts", "bundled-plugins");
            if (Directory.Exists(target))
            {
                return target;
            }
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("Could not find 'artifacts/bundled-plugins' directory.");
    }

    private PluginManager CreatePluginManager(PluginOptions options)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IStateHub, StateHub>();
        services.AddSingleton<IResourceStore, ResourceStore>();
        services.AddSingleton<ICommandDispatcher, CommandDispatcher>();
        var sp = services.BuildServiceProvider();

        return new PluginManager(
            Options.Create(options),
            sp,
            sp.GetRequiredService<IStateHub>(),
            sp.GetRequiredService<IResourceStore>(),
            NullLoggerFactory.Instance,
            NullLogger<PluginManager>.Instance);
    }

    [Fact]
    public async Task PluginManager_WhenEmptyUserDirectoryAndBundledEnabled_LoadsAllFiveOfficialPluginsAndNoTestPlugins()
    {
        var bundledDir = FindBundledArtifactsDirectory();
        var options = new PluginOptions
        {
            Directory = _tempUserPluginsDir,
            DataDirectory = _tempDataDir,
            BundledDirectory = bundledDir,
            IncludeBundledPlugins = true
        };

        var manager = CreatePluginManager(options);
        await manager.StartAsync(CancellationToken.None);

        try
        {
            var catalog = manager.GetCatalog();
            var pluginIds = catalog.Plugins.Select(p => p.Id).ToList();

            // Must include all 5 official plugins
            Assert.Contains("ezwin.audio-device", pluginIds);
            Assert.Contains("ezwin.media-playback", pluginIds);
            Assert.Contains("ezwin.oled-screen-saver", pluginIds);
            Assert.Contains("ezwin.application-launcher", pluginIds);
            Assert.Contains("ezwin.esports-mode", pluginIds);
            Assert.Equal(5, pluginIds.Count);

            // Must NOT include test dummy plugins
            Assert.DoesNotContain("test.plugin-a", pluginIds);
            Assert.DoesNotContain("test.plugin-b", pluginIds);
        }
        finally
        {
            await manager.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task PluginManager_WhenUserDirectoryHasOverridePlugin_PrefersUserDirectoryVersionOverBundled()
    {
        var bundledDir = FindBundledArtifactsDirectory();

        // Copy official application-launcher into user directory, but customize manifest Description
        var bundledLauncherDir = Path.Combine(bundledDir, "ezwin.application-launcher");
        var userLauncherDir = Path.Combine(_tempUserPluginsDir, "ezwin.application-launcher");
        Directory.CreateDirectory(userLauncherDir);

        foreach (var file in Directory.GetFiles(bundledLauncherDir, "*.*", SearchOption.AllDirectories))
        {
            var relPath = Path.GetRelativePath(bundledLauncherDir, file);
            var destPath = Path.Combine(userLauncherDir, relPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            File.Copy(file, destPath, true);
        }

        // Modify plugin.json in user directory
        var userManifestFile = Path.Combine(userLauncherDir, "plugin.json");
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(userManifestFile), jsonOptions)!;
        manifest.Description = "Custom User Overridden Launcher Description";
        File.WriteAllText(userManifestFile, JsonSerializer.Serialize(manifest, jsonOptions));

        var options = new PluginOptions
        {
            Directory = _tempUserPluginsDir,
            DataDirectory = _tempDataDir,
            BundledDirectory = bundledDir,
            IncludeBundledPlugins = true
        };

        var manager = CreatePluginManager(options);
        await manager.StartAsync(CancellationToken.None);

        try
        {
            var catalog = manager.GetCatalog();
            var launcher = catalog.Plugins.FirstOrDefault(p => p.Id == "ezwin.application-launcher");
            Assert.NotNull(launcher);
            Assert.Equal("Custom User Overridden Launcher Description", launcher.Description);

            // Other official plugins still loaded from bundled directory
            Assert.Contains(catalog.Plugins, p => p.Id == "ezwin.audio-device");
            Assert.Contains(catalog.Plugins, p => p.Id == "ezwin.media-playback");
            Assert.Contains(catalog.Plugins, p => p.Id == "ezwin.oled-screen-saver");
            Assert.Contains(catalog.Plugins, p => p.Id == "ezwin.esports-mode");
            Assert.Equal(5, catalog.Plugins.Count);
        }
        finally
        {
            await manager.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Host_DefaultConfiguration_WithoutCustomPluginsDirectory_ExposesAllFiveOfficialPluginsInCatalog()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    // Do NOT set Plugins:Directory
                    ["Plugins:DataDirectory"] = _tempDataDir,
                    ["Mdns:Enabled"] = "false",
                    ["Hosting:DisableSingleInstanceCheck"] = "true"
                });
            });
        });

        var client = factory.CreateClient();
        var response = await client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var catalog = await response.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);

        var pluginIds = catalog.Plugins.Select(p => p.Id).ToList();
        Assert.Contains("ezwin.audio-device", pluginIds);
        Assert.Contains("ezwin.media-playback", pluginIds);
        Assert.Contains("ezwin.oled-screen-saver", pluginIds);
        Assert.Contains("ezwin.application-launcher", pluginIds);
        Assert.Contains("ezwin.esports-mode", pluginIds);
        Assert.Equal(5, pluginIds.Count);

        Assert.DoesNotContain("test.plugin-a", pluginIds);
        Assert.DoesNotContain("test.plugin-b", pluginIds);
    }
}
