using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginDynamicImportTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public PluginDynamicImportTests()
    {
        _env = new TestHostEnvironment();
        // Remove test.plugin-b from plugins directory initially so we can dynamically import it as new
        var pluginBDir = Path.Combine(_env.PluginsDir, "test.plugin-b");
        if (Directory.Exists(pluginBDir))
        {
            Directory.Delete(pluginBDir, true);
        }
    }

    public void Dispose()
    {
        _env.Dispose();
    }

    private static byte[] CreatePluginZip(string sourceDir, string newPluginId, string newPluginName)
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
                    manifest.Id = newPluginId;
                    manifest.Name = newPluginName;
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

    [Fact]
    public async Task ImportPlugin_ZeroRestart_LoadsNewPlugin_BroadcastsSseAndEnablesCommands()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();

        // 1. Initial verification: dynamic.plugin is not loaded
        var initialCatalogRes = await client.GetAsync("/api/v3/catalog");
        var initialCatalog = await initialCatalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(initialCatalog);
        Assert.DoesNotContain(initialCatalog.Plugins, p => p.Id == "dynamic.plugin");

        // 2. Open SSE stream to verify catalog_changed event
        var sseReq = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        sseReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var sseRes = await client.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead);
        var sseStream = await sseRes.Content.ReadAsStreamAsync();
        var sseReader = new StreamReader(sseStream);

        // 3. Prepare zip archive from dev-plugins test.plugin-b
        var pluginBSource = Path.Combine(FindArtifactsDirectory(), "test.plugin-b");
        var zipBytes = CreatePluginZip(pluginBSource, "dynamic.plugin", "Dynamic Calculator");

        // 4. POST /api/v3/admin/plugins/import
        using var content = new ByteArrayContent(zipBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var importRes = await client.PostAsync("/api/v3/admin/plugins/import", content);

        var importContent = await importRes.Content.ReadAsStringAsync();
        Assert.True(importRes.IsSuccessStatusCode, $"Import failed with status {importRes.StatusCode}: {importContent}");
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var importResult = await importRes.Content.ReadFromJsonAsync<PluginImportResponse>();
        Assert.NotNull(importResult);
        Assert.True(importResult.Success);
        Assert.Equal("dynamic.plugin", importResult.PluginId);
        Assert.False(importResult.RestartRequired);

        // 5. Verify catalog_changed event received over SSE
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var receivedCatalogChanged = false;
        while (!cts.IsCancellationRequested && !receivedCatalogChanged)
        {
            var line = await sseReader.ReadLineAsync(cts.Token);
            if (line != null && line.StartsWith("event:") && line.Contains("catalog_changed"))
            {
                receivedCatalogChanged = true;
                break;
            }
        }
        Assert.True(receivedCatalogChanged, "Expected catalog_changed SSE event after dynamic plugin import");

        // 6. Verify public catalog immediately includes dynamic.plugin
        var newCatalogRes = await client.GetAsync("/api/v3/catalog");
        var newCatalog = await newCatalogRes.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(newCatalog);
        Assert.Contains(newCatalog.Plugins, p => p.Id == "dynamic.plugin");

        // 7. Verify command execution on the new plugin works zero-restart
        var cmdRes = await client.PostAsync("/api/v3/commands/dynamic.plugin/add", JsonContent.Create(new { a = 12, b = 30 }));
        Assert.Equal(HttpStatusCode.OK, cmdRes.StatusCode);
        var cmdResult = await cmdRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(cmdResult);
        Assert.True(cmdResult.Success);
        var dataNode = JsonSerializer.SerializeToNode(cmdResult.Data);
        Assert.Equal(42, dataNode?["sum"]?.GetValue<double>());

        // 8. Verify admin list shows dynamic.plugin as Ready
        var adminListRes = await client.GetAsync("/api/v3/admin/plugins");
        var adminList = await adminListRes.Content.ReadFromJsonAsync<AdminPluginListResponse>();
        Assert.NotNull(adminList);
        Assert.Contains(adminList.Plugins, p => p.Id == "dynamic.plugin" && p.Status == "Ready");
    }
}
