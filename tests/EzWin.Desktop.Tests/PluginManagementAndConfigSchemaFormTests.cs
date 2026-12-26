using System.IO.Compression;
using System.Net;
using System.Text.Json;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using Xunit;

namespace EzWin.Desktop.Tests;

public class PluginManagementAndConfigSchemaFormTests
{
    private const string Plugins = "/api/v3/admin/plugins";
    private const string Plugin = Plugins + "/local.launcher";

    [Fact]
    public async Task LocalAdministratorCanDisableEnableAndUninstallAnInstalledPlugin()
    {
        using var host = new HostBoundary();
        host.Get(Plugins, """{"plugins":[{"id":"local.launcher","isEnabled":true}]}""");
        host.Route(HttpMethod.Post, Plugin + "/disable", _ =>
        {
            host.Get(Plugins, """{"plugins":[{"id":"local.launcher","isEnabled":false}]}""");
            return Task.FromResult(HostBoundary.Json("""{"isEnabled":false,"status":"Disabled"}"""));
        });
        host.Route(HttpMethod.Post, Plugin + "/enable", _ =>
        {
            host.Get(Plugins, """{"plugins":[{"id":"local.launcher","isEnabled":true}]}""");
            return Task.FromResult(HostBoundary.Json("""{"isEnabled":true,"status":"Ready"}"""));
        });
        host.Route(HttpMethod.Post, Plugin + "/uninstall", _ =>
        {
            host.Get(Plugins, """{"plugins":[]}""");
            return Task.FromResult(HostBoundary.Json("""{"success":true}"""));
        });
        var management = new PluginManagementViewModel(host.Client);
        await management.InitializeAsync();

        await management.TogglePluginEnableAsync("local.launcher", false);
        Assert.False(Assert.Single(management.Plugins).IsEnabled);
        await management.TogglePluginEnableAsync("local.launcher", true);
        Assert.True(Assert.Single(management.Plugins).IsEnabled);
        await management.UninstallPluginAsync("local.launcher");
        Assert.Empty(management.Plugins);
    }

    [Fact]
    public async Task ImportSendsTheSelectedArchiveAndDoesNotTreatHostRejectionAsSuccess()
    {
        const string import = Plugins + "/import";
        using var host = new HostBoundary();
        host.Get(Plugins, """{"plugins":[]}""");
        host.Route(HttpMethod.Post, import, _ =>
        {
            host.Get(Plugins, """{"plugins":[{"id":"local.launcher"}]}""");
            return Task.FromResult(HostBoundary.Json("""{"success":true,"pluginId":"local.launcher"}"""));
        });
        var management = new PluginManagementViewModel(host.Client);
        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = new StreamWriter(zip.CreateEntry("plugin.json").Open()))
            entry.Write("""{"id":"local.launcher"}""");
        var package = archive.ToArray();
        archive.Position = 0;

        Assert.True(await management.ImportPluginAsync(archive, "launcher.ezplugin"));
        var request = Assert.Single(host.Requests(HttpMethod.Post, import));
        Assert.StartsWith("multipart/form-data;", request.ContentType);
        Assert.Contains("filename=launcher.ezplugin", request.Text);
        Assert.True(request.Body.AsSpan().IndexOf(package) >= 0, "Selected archive bytes are missing from the upload.");
        Assert.Equal("local.launcher", Assert.Single(management.Plugins).Id);

        host.Reply(HttpMethod.Post, import, """{"message":"Invalid package manifest"}""", HttpStatusCode.BadRequest);
        Assert.False(await management.ImportPluginAsync(new MemoryStream(package), "launcher.ezplugin"));
        Assert.Contains("Invalid package manifest", management.StatusMessage);
    }

    [Fact]
    public async Task SavingAnEditedLauncherAllowlistPreservesUneditedConfiguration()
    {
        const string config = Plugin + "/config";
        using var host = new HostBoundary();
        var schema = """
            {"type":"object","properties":{"entries":{"type":"array","items":{"type":"object","properties":{
              "id":{"type":"string"},"name":{"type":"string"},"executablePath":{"type":"string"}
            }}}}}
            """;
        host.Get(Plugins, $$"""{"plugins":[{"id":"local.launcher","configSchema":{{JsonSerializer.Serialize(schema)}}}]}""");
        host.Get(config, """
            {"entries":[{"id":"editor","name":"Editor","executablePath":"editor.exe","arguments":"--safe"},
                        {"id":"calculator","name":"Calculator","executablePath":"calc.exe"}],"retainHistory":true}
            """);
        host.Reply(HttpMethod.Put, config, "{}");
        var management = new PluginManagementViewModel(host.Client);
        await management.InitializeAsync();
        management.SelectedPlugin = Assert.Single(management.Plugins);
        await management.LoadPluginConfigAsync("local.launcher");
        var entries = Assert.IsType<ConfigObjectArrayFieldViewModel>(Assert.Single(management.ConfigFields));

        Edit(entries.Rows[0], "name", "Text editor");
        entries.RemoveRow(entries.Rows[1]);
        var terminal = entries.CreateRow();
        Edit(terminal, "id", "terminal");
        Edit(terminal, "name", "Terminal");
        Edit(terminal, "executablePath", "terminal.exe");
        entries.AddRow(terminal);
        management.SyncFormToJson();

        Assert.True(await management.SavePluginConfigAsync("local.launcher", management.CurrentConfigJson));
        Assert.Single(host.Requests(HttpMethod.Put, config)).AssertJson("""
            {"entries":[{"id":"editor","name":"Text editor","executablePath":"editor.exe","arguments":"--safe"},
                        {"id":"terminal","name":"Terminal","executablePath":"terminal.exe"}],"retainHistory":true}
            """);
    }

    [Fact]
    public async Task OpeningPluginDirectoryKeepsUiResponsiveWhileHostReturnsThePath()
    {
        const string folder = @"D:\Local Plugins";
        using var ui = new UiThread();
        using var host = new HostBoundary();
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Route(HttpMethod.Get, "/api/v3/admin/system/settings", _ => { requested.SetResult(); return reply.Task; });
        host.Get(Plugins, """{"plugins":[{"id":"local.launcher"}]}""");
        var launcher = new ShellBoundary();
        var management = new PluginManagementViewModel(host.Client, fsLauncher: launcher);

        var open = ui.InvokeAsync(management.OpenPluginsDirectoryAsync);
        await requested.Task.WaitAsync(HostBoundary.Deadline);
        try
        {
            await ui.InvokeAsync(management.RefreshAsync);
            Assert.Equal("local.launcher", Assert.Single(management.Plugins).Id);
        }
        finally { reply.SetResult(HostBoundary.Json("""{"pluginsDirectory":"D:\\Local Plugins"}""")); }
        await open;
        Assert.Equal(folder, launcher.OpenedPath);
    }

    private static void Edit(ConfigObjectRowViewModel row, string key, string text) =>
        Assert.IsType<ConfigStringFieldViewModel>(row.Fields.Single(field => field.Key == key)).Value = text;

    private sealed class ShellBoundary : IFileSystemLauncher
    {
        public string? OpenedPath { get; private set; }
        public bool OpenDirectory(string directoryPath) { OpenedPath = directoryPath; return true; }
    }
}
