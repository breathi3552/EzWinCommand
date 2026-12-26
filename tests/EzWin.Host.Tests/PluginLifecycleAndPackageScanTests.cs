using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginLifecycleAndPackageScanTests
{
    private const string A = "sample.plugin-a";
    private const string B = "sample.plugin-b";
    private const string Admin = "/api/v3/admin/plugins";
    private const string Config = Admin + "/" + A + "/config";

    [Fact]
    public async Task DropInPackageBecomesCallableOnTheSameHostWithoutRestart()
    {
        using var host = new TestHostFixture();
        var incoming = host.DeployPlugin(B, Path.Combine(host.TempDataRoot, "incoming"));
        using var desktop = host.CreateLoopbackClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Empty(await CatalogAsync(desktop));
        using var events = await HostEvents.OpenAsync(desktop, deadline.Token);

        Directory.Move(incoming, Path.Combine(host.TempPluginsDir, B));

        await events.ReadUntilAsync("catalog_changed", deadline.Token);
        Assert.Equal(B, Assert.Single(await CatalogAsync(desktop))!["id"]!.GetValue<string>());
        await AssertAdditionAsync(desktop);
    }

    [Fact]
    public async Task ImportedUpdateBecomesLiveAtRestartWithoutLosingUserConfig()
    {
        using var host = new TestHostFixture();
        var source = host.DeployPlugin(A, Path.Combine(host.TempDataRoot, "package"));
        using var before = host.CreateLoopbackClient();
        var installed = await ImportAsync(before, source);
        Assert.False(installed["restartRequired"]!.GetValue<bool>());
        await AssertEchoAsync(before);
        using var save = await before.PutAsJsonAsync(Config, new { intervalSeconds = 24 });
        save.EnsureSuccessStatusCode();

        var manifest = Path.Combine(source, "plugin.json");
        var updated = JsonNode.Parse(File.ReadAllText(manifest))!;
        updated["version"] = "2.0.0";
        File.WriteAllText(manifest, updated.ToJsonString());
        var update = await ImportAsync(before, source);
        Assert.True(update["restartRequired"]!.GetValue<bool>());
        Assert.Equal("1.0.0", Assert.Single(await CatalogAsync(before))!["version"]!.GetValue<string>());

        // 上次卸载留下的文件仍被占用，不应阻止新版本生效。
        var quarantine = Directory.CreateDirectory(Path.Combine(host.TempPluginsDir, A + ".deleting"));
        using var locked = File.Create(Path.Combine(quarantine.FullName, "in-use"));

        host.Restart();
        using var after = host.CreateLoopbackClient();
        Assert.Equal("2.0.0", Assert.Single(await CatalogAsync(after))!["version"]!.GetValue<string>());
        Assert.Equal(24, (await after.GetFromJsonAsync<JsonNode>(Config))!["intervalSeconds"]!.GetValue<int>());
        await AssertEchoAsync(after);
    }

    [Fact]
    public async Task InterruptedReplacementRestoresThePreviousPackageWhenNoNewVersionRemains()
    {
        using var host = new TestHostFixture();
        var installed = host.DeployPlugin(A);
        Directory.Move(installed, installed + ".previous");

        using var desktop = host.CreateLoopbackClient();
        Assert.Equal("1.0.0", Assert.Single(await CatalogAsync(desktop))!["version"]!.GetValue<string>());
        await AssertEchoAsync(desktop);
    }

    [Fact]
    public async Task BundledPluginsStayAvailableButAnUninstalledExternalPluginDoesNotReturn()
    {
        using var fixture = new TestHostFixture();
        var bundledRoot = Path.Combine(fixture.TempDataRoot, "bundled");
        // Use a separate host data root so the bundled package is outside its writable plugin directory.
        using var host = new TestHostFixture(new Dictionary<string, string?> { ["Plugins:BundledDirectory"] = bundledRoot });
        fixture.DeployPlugin(B, Path.Combine(bundledRoot, B));
        host.DeployPlugin(A);
        using var before = host.CreateLoopbackClient();
        using var bundled = await before.PostAsync($"{Admin}/{B}/uninstall", null);
        Assert.Equal(HttpStatusCode.BadRequest, bundled.StatusCode);
        await AssertAdditionAsync(before);

        await AssertEchoAsync(before);
        var update = await ImportAsync(before, fixture.DeployPlugin(A));
        Assert.True(update["restartRequired"]!.GetValue<bool>());
        var staged = await AdminPluginAsync(before, A);
        Assert.True(staged["hasStagingUpdate"]!.GetValue<bool>());
        Assert.False(staged["isPendingDelete"]!.GetValue<bool>());

        using var removed = await before.PostAsync($"{Admin}/{A}/uninstall", null);
        Assert.True((await removed.JsonAsync())["restartRequired"]!.GetValue<bool>());
        var pending = await AdminPluginAsync(before, A);
        Assert.True(pending["isPendingDelete"]!.GetValue<bool>());
        Assert.True(pending["hasStagingUpdate"]!.GetValue<bool>());
        await AssertDisabledAsync(before);

        host.Restart();
        using var after = host.CreateLoopbackClient();
        Assert.Empty(Directory.EnumerateDirectories(host.TempPluginsDir));
        Assert.Equal(B, Assert.Single(await CatalogAsync(after))!["id"]!.GetValue<string>());
        await AssertAdditionAsync(after);
    }

    [Fact]
    public async Task DisabledPluginAndItsStateStayHiddenAcrossRestartWhileOtherPluginsRemainCallable()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        host.DeployPlugin(B);
        using var before = host.CreateLoopbackClient();
        await AssertEchoAsync(before);
        Assert.NotNull((await before.GetFromJsonAsync<JsonNode>("/api/v3/state"))!["states"]![A]);
        using var disabled = await before.PostAsync($"{Admin}/{A}/disable", null);
        disabled.EnsureSuccessStatusCode();
        await AssertDisabledAsync(before);

        host.Restart();
        using var after = host.CreateLoopbackClient();
        await AssertDisabledAsync(after);
        using var enabled = await after.PostAsync($"{Admin}/{A}/enable", null);
        enabled.EnsureSuccessStatusCode();
        await AssertEchoAsync(after);
        Assert.Contains(await CatalogAsync(after), plugin => plugin!["id"]!.GetValue<string>() == A);
    }

    [Fact]
    public async Task ConfigurationIsPersistedBeforeLiveApplyAndCanBeSavedWhileDisabled()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin(A);
        using var desktop = host.CreateLoopbackClient();
        var cannotApplyLive = new { intervalSeconds = 13 };
        using var refused = await desktop.PutAsJsonAsync(Config, cannotApplyLive);
        Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);
        Assert.Equal(13, (await desktop.GetFromJsonAsync<JsonNode>(Config))!["intervalSeconds"]!.GetValue<int>());

        using var valid = await desktop.PutAsJsonAsync(Config, new { intervalSeconds = 21 });
        valid.EnsureSuccessStatusCode();
        using var invalid = await desktop.PutAsJsonAsync(Config, new { intervalSeconds = 61 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(21, (await desktop.GetFromJsonAsync<JsonNode>("/api/v3/state"))!["states"]![A]?["intervalSeconds"]?.GetValue<int>());
        Assert.Equal(21, (await desktop.GetFromJsonAsync<JsonNode>(Config))!["intervalSeconds"]!.GetValue<int>());

        using var disabled = await desktop.PostAsync($"{Admin}/{A}/disable", null);
        disabled.EnsureSuccessStatusCode();
        using var saved = await desktop.PutAsJsonAsync(Config, cannotApplyLive);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        host.Restart();
        using var restored = host.CreateLoopbackClient();
        Assert.Equal(13, (await restored.GetFromJsonAsync<JsonNode>(Config))!["intervalSeconds"]!.GetValue<int>());
    }

    [Fact]
    public async Task FaultedPackageIsReportedToManagementButDoesNotDisruptHealthyPlugins()
    {
        using var host = new TestHostFixture();
        var broken = host.DeployPlugin(A);
        File.WriteAllText(Path.Combine(broken, "TestPluginA.dll"), "This is not a loadable plugin assembly.");
        host.DeployPlugin(B);
        using var desktop = host.CreateLoopbackClient();
        Assert.Equal(B, Assert.Single(await CatalogAsync(desktop))!["id"]!.GetValue<string>());
        var failed = await AdminPluginAsync(desktop, A);
        Assert.Equal("Faulted", failed["status"]!.GetValue<string>());
        using var notCallable = await desktop.PluginCommandAsync(A, "echo", """{"message":"check"}""");
        Assert.Equal("PLUGIN_DISABLED", (await notCallable.JsonAsync(HttpStatusCode.BadRequest))["errorCode"]!.GetValue<string>());
        await AssertAdditionAsync(desktop);
    }

    private static async Task<JsonNode> ImportAsync(HttpClient client, string directory)
    {
        using var zip = new MemoryStream();
        ZipFile.CreateFromDirectory(directory, zip);
        zip.Position = 0;
        using var upload = new StreamContent(zip);
        using var response = await client.PostAsync(Admin + "/import", upload);
        return await response.JsonAsync();
    }

    private static async Task<JsonNode> AdminPluginAsync(HttpClient client, string id)
    {
        var plugins = (await client.GetFromJsonAsync<JsonNode>(Admin))!["plugins"]!.AsArray();
        return Assert.Single(plugins, plugin => plugin!["id"]!.GetValue<string>() == id)!;
    }

    private static async Task<JsonArray> CatalogAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonNode>("/api/v3/catalog"))!["plugins"]!.AsArray();

    private static async Task AssertDisabledAsync(HttpClient client)
    {
        Assert.Equal(B, Assert.Single(await CatalogAsync(client))!["id"]!.GetValue<string>());
        Assert.False((await client.GetFromJsonAsync<JsonNode>("/api/v3/state"))!["states"]!.AsObject().ContainsKey(A));
        using var denied = await client.PluginCommandAsync(A, "echo", """{"message":"check"}""");
        Assert.Equal("PLUGIN_DISABLED", (await denied.JsonAsync(HttpStatusCode.BadRequest))["errorCode"]!.GetValue<string>());
        await AssertAdditionAsync(client);
    }

    private static async Task AssertEchoAsync(HttpClient client)
    {
        using var response = await client.PluginCommandAsync(A, "echo", """{"message":"hello"}""");
        Assert.Equal("hello", (await response.JsonAsync())["data"]!["reply"]!.GetValue<string>());
    }

    private static async Task AssertAdditionAsync(HttpClient client)
    {
        using var response = await client.PluginCommandAsync(B, "add", """{"a":4,"b":8}""");
        Assert.Equal(12, (await response.JsonAsync())["data"]!["sum"]!.GetValue<double>());
    }
}
