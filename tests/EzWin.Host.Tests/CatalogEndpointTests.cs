using System.Net;
using System.Net.Http.Json;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EzWin.Host.Tests;

public class EzWinHostFixture : WebApplicationFactory<Program>
{
    public string PluginsDirectory { get; }

    public EzWinHostFixture()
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

    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), "EzWinFixture_" + Guid.NewGuid().ToString("N"));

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
                ["Hosting:DisableSingleInstanceCheck"] = "true"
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

public class CatalogEndpointTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public CatalogEndpointTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task GetCatalog_ReturnsReadyPluginsAndUiDescriptors()
    {
        var response = await _client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var catalog = await response.Content.ReadFromJsonAsync<CatalogResponse>();
        Assert.NotNull(catalog);
        Assert.Contains(catalog.Plugins, p => p.Id == "test.plugin-a");
        Assert.Contains(catalog.Plugins, p => p.Id == "test.plugin-b");

        var pluginA = catalog.Plugins.First(p => p.Id == "test.plugin-a");
        Assert.Equal("Test Plugin A", pluginA.Name);
        Assert.Contains(pluginA.Commands, c => c.Id == "echo");
        Assert.NotNull(pluginA.Ui);
        Assert.NotNull(pluginA.Ui.Root);
        var section = Assert.IsType<SectionNode>(pluginA.Ui.Root);
        Assert.True(section.Collapsible);

        // Verify the 11 declarative UI node models deserialized polymorphically
        Assert.Contains(section.Children, node => node is RowNode);
        var row = (RowNode)section.Children.First(node => node is RowNode);
        Assert.Contains(row.Children, node => node is ImageNode);
        Assert.Contains(row.Children, node => node is ColumnNode);

        var column = (ColumnNode)row.Children.First(node => node is ColumnNode);
        Assert.Contains(column.Children, node => node is TextNode);

        Assert.Contains(section.Children, node => node is ProgressNode);
        Assert.Contains(section.Children, node => node is InputNode);
        Assert.Contains(section.Children, node => node is SwitchNode);
        Assert.Contains(section.Children, node => node is SelectNode);
        Assert.Contains(section.Children, node => node is SliderNode);
        Assert.Contains(section.Children, node => node is ButtonNode);
    }
}
