using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginStagingAndUninstallTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public PluginStagingAndUninstallTests()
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
    public async Task Uninstall_MarksPendingDelete_AndCleansUpOnRestart_PreservingUserConfig()
    {
        // 1. Pre-create user config in data/config/test.plugin-a.json
        var configFile = Path.Combine(_env.ConfigDir, "test.plugin-a.json");
        File.WriteAllText(configFile, """{"keepMyConfig": true}""");

        using (var factory = _env.CreateFactory())
        {
            var client = factory.CreateClient();

            // 2. Call uninstall API
            var uninstallRes = await client.PostAsync("/api/v3/admin/plugins/test.plugin-a/uninstall", null);
            Assert.Equal(HttpStatusCode.OK, uninstallRes.StatusCode);
            var uninstallDto = await uninstallRes.Content.ReadFromJsonAsync<PluginUninstallResponse>();
            Assert.NotNull(uninstallDto);
            Assert.True(uninstallDto.Success);
            Assert.True(uninstallDto.RestartRequired);
            Assert.Equal("test.plugin-a", uninstallDto.PluginId);

            // 3. Verify .pending-delete file written to disk
            var pendingDeleteFile = Path.Combine(_env.PluginsDir, "test.plugin-a", ".pending-delete");
            Assert.True(File.Exists(pendingDeleteFile));

            // 4. Verify admin list marks isPendingDelete
            var listRes = await client.GetAsync("/api/v3/admin/plugins");
            var adminList = await listRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
            Assert.NotNull(adminList);
            var item = adminList.Plugins.First(p => p.Id == "test.plugin-a");
            Assert.True(item.IsPendingDelete);
        }

        // 5. Simulate Host Restart: create a fresh factory instance
        using (var restartedFactory = _env.CreateFactory())
        {
            var client = restartedFactory.CreateClient();

            // 6. Verify directory was physically removed before loading
            var pluginDir = Path.Combine(_env.PluginsDir, "test.plugin-a");
            Assert.False(Directory.Exists(pluginDir));

            // 7. Verify plugin is not in catalog or admin list
            var catalogRes = await client.GetAsync("/api/v3/catalog");
            var catalog = await catalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
            Assert.NotNull(catalog);
            Assert.DoesNotContain(catalog.Plugins, p => p.Id == "test.plugin-a");

            var adminListRes = await client.GetAsync("/api/v3/admin/plugins");
            var adminList = await adminListRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
            Assert.NotNull(adminList);
            Assert.DoesNotContain(adminList.Plugins, p => p.Id == "test.plugin-a");

            // 8. Crucial check: User config in data/config/test.plugin-a.json must be preserved!
            Assert.True(File.Exists(configFile));
            var savedConfig = File.ReadAllText(configFile);
            Assert.Contains("keepMyConfig", savedConfig);
        }
    }

    [Fact]
    public async Task UpdateLoadedPlugin_StagesUpdate_AndAtomicallyReplacesOnRestart_PreservingUserConfig()
    {
        // 1. Pre-create user config in data/config/test.plugin-b.json
        var configFile = Path.Combine(_env.ConfigDir, "test.plugin-b.json");
        File.WriteAllText(configFile, """{"userSetting": "custom-value-123"}""");

        using (var factory = _env.CreateFactory())
        {
            var client = factory.CreateClient();

            // 2. Prepare updated zip package with version 2.0.0
            var pluginBSource = Path.Combine(FindArtifactsDirectory(), "test.plugin-b");
            var updatedZip = CreatePluginZipWithVersion(pluginBSource, "test.plugin-b", "2.0.0", "Test Plugin B Updated");

            // 3. Upload new package for already loaded plugin test.plugin-b
            using var content = new ByteArrayContent(updatedZip);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            var importRes = await client.PostAsync("/api/v3/admin/plugins/import", content);
            Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
            var importResult = await importRes.Content.ReadFromJsonAsync<PluginImportResponse>();
            Assert.NotNull(importResult);
            Assert.True(importResult.Success);
            Assert.True(importResult.RestartRequired);
            Assert.Equal("test.plugin-b", importResult.PluginId);

            // 4. Verify test.plugin-b.staging exists on disk
            var stagingDir = Path.Combine(_env.PluginsDir, "test.plugin-b.staging");
            Assert.True(Directory.Exists(stagingDir));

            // 5. Verify admin list marks hasStagingUpdate
            var listRes = await client.GetAsync("/api/v3/admin/plugins");
            var adminList = await listRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
            Assert.NotNull(adminList);
            var item = adminList.Plugins.First(p => p.Id == "test.plugin-b");
            Assert.True(item.HasStagingUpdate);

            // 6. Current catalog should still reflect version 1.0.0 (no crash, live until restart)
            var currentCatalogRes = await client.GetAsync("/api/v3/catalog");
            var currentCatalog = await currentCatalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
            Assert.NotNull(currentCatalog);
            var currentPluginB = currentCatalog.Plugins.First(p => p.Id == "test.plugin-b");
            Assert.Equal("1.0.0", currentPluginB.Version);
        }

        // 7. Simulate Host Restart: create a fresh factory instance
        using (var restartedFactory = _env.CreateFactory())
        {
            var client = restartedFactory.CreateClient();

            // 8. Verify staging directory is cleaned up and replaced into main directory
            var stagingDir = Path.Combine(_env.PluginsDir, "test.plugin-b.staging");
            Assert.False(Directory.Exists(stagingDir));

            var mainDir = Path.Combine(_env.PluginsDir, "test.plugin-b");
            Assert.True(Directory.Exists(mainDir));

            // 9. Verify catalog now reflects updated version 2.0.0 and updated name
            var catalogRes = await client.GetAsync("/api/v3/catalog");
            var catalog = await catalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
            Assert.NotNull(catalog);
            var updatedPluginB = catalog.Plugins.First(p => p.Id == "test.plugin-b");
            Assert.Equal("2.0.0", updatedPluginB.Version);
            Assert.Equal("Test Plugin B Updated", updatedPluginB.Name);

            // 10. Crucial check: User config in data/config/test.plugin-b.json must be preserved!
            Assert.True(File.Exists(configFile));
            var savedConfig = File.ReadAllText(configFile);
            Assert.Contains("custom-value-123", savedConfig);
        }
    }
}
