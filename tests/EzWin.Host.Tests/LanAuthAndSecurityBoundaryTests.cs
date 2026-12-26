using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace EzWin.Host.Tests;

public class LanAuthAndSecurityBoundaryTests
{
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("not-a-credential", null, null)]
    [InlineData(null, "X-Forwarded-For", "127.0.0.1")]
    [InlineData(null, "X-Forwarded-For", "::1")]
    [InlineData(null, "X-EzWin-Simulated-Remote-Ip", "127.0.0.1")]
    [InlineData(null, "X-Real-IP", "127.0.0.1")]
    public async Task UnpairedLanRequestsCannotUseControlOrBorrowLoopbackPrivilege(string? key, string? header, string? value)
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var remote = host.CreateRemoteClient(key);
        if (header is not null) remote.DefaultRequestHeaders.Add(header, value);

        using var local = await desktop.GetAsync("/api/v3/state");
        local.EnsureSuccessStatusCode();
        foreach (var path in new[] { "/api/v3/state", "/api/v3/catalog" })
        {
            using var denied = await remote.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
    }

    [Fact]
    public async Task PairedDevicesCanControlTheHostButCannotReadLocalManagementEndpoints()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var device = await PairingHttp.PairAsync(unpaired, desktop, "Phone");
        using var remote = host.CreateRemoteClient(device.Key);
        using var catalog = await remote.GetAsync("/api/v3/catalog");
        catalog.EnsureSuccessStatusCode();

        foreach (var path in new[] { "/api/v3/admin/pairing/requests", "/api/v3/admin/plugins", "/api/system/settings", "/api/system/logs" })
        {
            using var permitted = await desktop.GetAsync(path);
            permitted.EnsureSuccessStatusCode();
            using var denied = await remote.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
    }

    [Fact]
    public async Task PairedDevicesCanRenameEachOtherButPublicDeviceIdsAreNotCredentials()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var phone = await PairingHttp.PairAsync(unpaired, desktop, "Phone");
        var tablet = await PairingHttp.PairAsync(unpaired, desktop, "Tablet");
        Assert.True(phone.Key != tablet.Key, "Each device must receive an independent credential.");
        using var phoneClient = host.CreateRemoteClient(phone.Key);
        using var tabletClient = host.CreateRemoteClient(tablet.Key);
        using var rename = await phoneClient.PutAsJsonAsync($"/api/v3/devices/{tablet.Id}", new { deviceName = "客厅平板" });
        rename.EnsureSuccessStatusCode();

        var rows = await PairingHttp.ListAsync(tabletClient);
        var current = Assert.Single(rows, row => row!["isCurrent"]!.GetValue<bool>())!;
        Assert.Equal(tablet.Id, current["deviceId"]!.GetValue<string>());
        Assert.Equal("客厅平板", current["deviceName"]!.GetValue<string>());
        Assert.Equal(new[] { "createdAt", "deviceId", "deviceName", "isCurrent", "lastSeenAt" },
            current.AsObject().Select(field => field.Key).Order());
        Assert.All(await PairingHttp.ListAsync(desktop), row => Assert.False(row!["isCurrent"]!.GetValue<bool>()));
        using var publicId = host.CreateRemoteClient(tablet.Id);
        using var rejected = await publicId.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Fact]
    public async Task PublishedCoverIsPrivateAndAccessibleOnlyToPairedClients()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var device = await PairingHttp.PairAsync(unpaired, desktop, "Phone");
        using var remote = host.CreateRemoteClient(device.Key);
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg==");
        var id = await PublishCoverAsync(desktop, bytes);
        var path = $"/api/v3/resources/{id}";
        using var denied = await unpaired.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var received = await remote.GetAsync(path);
        received.EnsureSuccessStatusCode();
        Assert.True(received.Headers.CacheControl?.Private);
        Assert.Equal("image/png", received.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await received.Content.ReadAsByteArrayAsync());
        using var unknown = await remote.GetAsync("/api/v3/resources/" + new string('0', 64));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task BoundedCoverCacheShowsRecentResourcesAndRejectsOversizedOnes()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var desktop = host.CreateLoopbackClient();
        var first = await PublishCoverAsync(desktop, [0]);
        using var initial = await desktop.GetAsync($"/api/v3/resources/{first}");
        initial.EnsureSuccessStatusCode();

        var recent = first;
        for (byte index = 1; index <= 64; index++)
            recent = await PublishCoverAsync(desktop, [index]);
        var oversized = await PublishCoverAsync(desktop, new byte[5 * 1024 * 1024 + 1]);

        using var old = await desktop.GetAsync($"/api/v3/resources/{first}");
        Assert.Equal(HttpStatusCode.NotFound, old.StatusCode);
        using var huge = await desktop.GetAsync($"/api/v3/resources/{oversized}");
        Assert.Equal(HttpStatusCode.NotFound, huge.StatusCode);
        Assert.Equal(new byte[] { 64 }, await desktop.GetByteArrayAsync($"/api/v3/resources/{recent}"));
    }

    private static async Task<string> PublishCoverAsync(HttpClient client, byte[] bytes)
    {
        using var response = await client.PluginCommandAsync("sample.plugin-a", "resource", JsonSerializer.Serialize(new { bytes }));
        return (await response.JsonAsync())["data"]!["resourceId"]!.GetValue<string>();
    }
}
