using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Host.Hosting;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginRestartLifecycleTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public PluginRestartLifecycleTests()
    {
        _env = new TestHostEnvironment();
    }

    public void Dispose()
    {
        _env.Dispose();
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

    private static byte[] CreatePluginZipWithVersion(string sourceDir, string pluginId, string newVersion, string newName)
    {
        using var memoryStream = new MemoryStream();
        using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
        {
            foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(sourceDir, file);
                if (relativePath.Equals("plugin.json", StringComparison.OrdinalIgnoreCase))
                {
                    var manifestText = File.ReadAllText(file);
                    var manifest = JsonSerializer.Deserialize<PluginManifest>(manifestText, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    })!;
                    manifest.Id = pluginId;
                    manifest.Version = newVersion;
                    manifest.Name = newName;
                    var entry = archive.CreateEntry("plugin.json");
                    using var entryStream = entry.Open();
                    using var writer = new StreamWriter(entryStream);
                    writer.Write(JsonSerializer.Serialize(manifest));
                }
                else
                {
                    archive.CreateEntryFromFile(file, relativePath);
                }
            }
        }
        return memoryStream.ToArray();
    }

    [Fact]
    public async Task InitialImportOfNewPlugin_DoesNotTriggerScheduleRestart()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();
        var coordinator = factory.Services.GetRequiredService<IHostRestartCoordinator>();

        // Ensure initially not scheduled
        Assert.False(coordinator.IsRestartScheduled);
        Assert.Equal(0, coordinator.RestartCount);

        // Import a completely new plugin (e.g. "test.brand-new-plugin") based on test.plugin-a code
        var pluginASource = Path.Combine(FindArtifactsDirectory(), "test.plugin-a");
        var newPluginZip = CreatePluginZipWithVersion(pluginASource, "test.brand-new-plugin", "1.0.0", "Brand New Plugin");

        using var content = new ByteArrayContent(newPluginZip);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var importRes = await client.PostAsync("/api/v3/admin/plugins/import", content);
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var importResult = await importRes.Content.ReadFromJsonAsync<PluginImportResponse>();
        Assert.NotNull(importResult);
        Assert.True(importResult.Success);
        Assert.False(importResult.RestartRequired);

        // Verification: initial import must NOT trigger ScheduleRestart
        Assert.False(coordinator.IsRestartScheduled);
        Assert.Equal(0, coordinator.RestartCount);
    }

    [Fact]
    public async Task StagingUpdateOfLoadedPlugin_TriggersScheduleRestart()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();
        var coordinator = factory.Services.GetRequiredService<IHostRestartCoordinator>();

        Assert.False(coordinator.IsRestartScheduled);

        // Update already loaded test.plugin-b
        var pluginBSource = Path.Combine(FindArtifactsDirectory(), "test.plugin-b");
        var updatedZip = CreatePluginZipWithVersion(pluginBSource, "test.plugin-b", "2.0.0", "Test Plugin B Staged");

        using var content = new ByteArrayContent(updatedZip);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var importRes = await client.PostAsync("/api/v3/admin/plugins/import", content);
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var importResult = await importRes.Content.ReadFromJsonAsync<PluginImportResponse>();
        Assert.NotNull(importResult);
        Assert.True(importResult.Success);
        Assert.True(importResult.RestartRequired);

        // Verification: staging update MUST trigger ScheduleRestart
        Assert.True(coordinator.IsRestartScheduled);
        Assert.True(coordinator.RestartCount >= 1);
        Assert.Contains("test.plugin-b", coordinator.LastRestartReason);
        Assert.Contains("staged for update", coordinator.LastRestartReason);
    }

    [Fact]
    public async Task UninstallOfLoadedPlugin_TriggersScheduleRestart()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();
        var coordinator = factory.Services.GetRequiredService<IHostRestartCoordinator>();

        Assert.False(coordinator.IsRestartScheduled);

        // Uninstall loaded test.plugin-a
        var uninstallRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/uninstall", null);
        Assert.Equal(HttpStatusCode.OK, uninstallRes.StatusCode);
        var uninstallResult = await uninstallRes.Content.ReadFromJsonAsync<PluginUninstallResponse>();
        Assert.NotNull(uninstallResult);
        Assert.True(uninstallResult.Success);
        Assert.True(uninstallResult.RestartRequired);

        // Verification: uninstall pending-delete MUST trigger ScheduleRestart
        Assert.True(coordinator.IsRestartScheduled);
        Assert.True(coordinator.RestartCount >= 1);
        Assert.Contains("test.plugin-a", coordinator.LastRestartReason);
        Assert.Contains("marked for uninstall", coordinator.LastRestartReason);
    }
}
