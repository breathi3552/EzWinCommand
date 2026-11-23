using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Devices;
using EzWin.Host.Resources;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class LanAuthAndSecurityBoundaryTests
{
    private static (string DeviceId, string DeviceKey) RegisterTestDevice(TestHostFixture fixture, string deviceName)
    {
        var deviceStore = fixture.Factory.Services.GetRequiredService<IDeviceStore>();
        var deviceId = Guid.NewGuid().ToString("N");
        var rawKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        using var sha256 = SHA256.Create();
        var keyHash = Convert.ToHexString(sha256.ComputeHash(Encoding.UTF8.GetBytes(rawKey)));

        deviceStore.AddDevice(new PairedDeviceRecord
        {
            DeviceId = deviceId,
            DeviceName = deviceName,
            KeyHash = keyHash,
            CreatedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow
        });

        return (deviceId, rawKey);
    }

    [Fact]
    public async Task LoopbackClient_AccessesControlAndAdminEndpoints_WithoutBearerToken()
    {
        // DEV-09, S-001: Localhost Loopback has unauthenticated administrative privilege
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateLoopbackClient();

        var stateRes = await client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);

        var adminRes = await client.GetAsync("/api/v3/admin/pairing/requests");
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
    }

    [Fact]
    public async Task RemoteLanClient_WithoutToken_RejectedWith401Unauthorized()
    {
        // DEV-09: Remote requests MUST require Bearer Device Key
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateRemoteClient();

        var stateRes = await client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.Unauthorized, stateRes.StatusCode);

        var catalogRes = await client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.Unauthorized, catalogRes.StatusCode);
    }

    [Fact]
    public async Task RemoteLanClient_WithInvalidToken_RejectedWith401Unauthorized()
    {
        // DEV-09: Unrecognized or forged Bearer token must return 401
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateRemoteClient(bearerToken: "completely-invalid-device-key");

        var stateRes = await client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.Unauthorized, stateRes.StatusCode);
    }

    [Theory]
    [InlineData("X-Forwarded-For", "127.0.0.1")]
    [InlineData("X-Forwarded-For", "::1")]
    [InlineData("X-EzWin-Simulated-Remote-Ip", "127.0.0.1")]
    [InlineData("X-Real-IP", "127.0.0.1")]
    public async Task RemoteLanClient_ForgingHeadersToSpoofLoopback_StrictlyRejectedWith401(string headerName, string headerValue)
    {
        // RISK-06, S-001: Loopback privilege strictly inspects Connection.RemoteIpAddress.
        // Attackers on LAN attempting to inject headers MUST NOT bypass authentication!
        using var fixture = new TestHostFixture();
        using var client = fixture.CreateRemoteClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v3/state");
        request.Headers.Add(headerName, headerValue);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RemoteLanClient_WithValidDeviceToken_CanAccessControlPlane()
    {
        // DEV-09, S-001: Paired device with valid token can access catalog and state
        using var fixture = new TestHostFixture();
        var (_, rawKey) = RegisterTestDevice(fixture, "Mobile Phone");
        using var client = fixture.CreateRemoteClient(bearerToken: rawKey);

        var stateRes = await client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);

        var catalogRes = await client.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catalogRes.StatusCode);
    }

    [Fact]
    public async Task RemoteLanClient_EvenWithValidDeviceToken_ForbiddenFromAdminEndpoints()
    {
        // S-001, HOST-04: Admin and system endpoints (/api/v3/admin/*, /api/system/*) strictly forbidden from remote LAN (403)
        using var fixture = new TestHostFixture();
        var (_, rawKey) = RegisterTestDevice(fixture, "Mobile Phone");
        using var client = fixture.CreateRemoteClient(bearerToken: rawKey);

        var pairingRequestsRes = await client.GetAsync("/api/v3/admin/pairing/requests");
        Assert.Equal(HttpStatusCode.Forbidden, pairingRequestsRes.StatusCode);

        var pluginsRes = await client.GetAsync("/api/v3/admin/plugins");
        Assert.Equal(HttpStatusCode.Forbidden, pluginsRes.StatusCode);

        var systemSettingsRes = await client.GetAsync("/api/system/settings");
        Assert.Equal(HttpStatusCode.Forbidden, systemSettingsRes.StatusCode);

        var systemLogsRes = await client.GetAsync("/api/system/logs");
        Assert.Equal(HttpStatusCode.Forbidden, systemLogsRes.StatusCode);
    }

    [Fact]
    public async Task RemoteLanClient_EvenWithValidDeviceToken_ForbiddenFromRevokingOtherDevices()
    {
        // Requirement (Step 3.2): 远端已配对 Bearer Token 允许访问控制面，但严禁越权访问管理面（修改/吊销其他设备必须返回 403）
        using var fixture = new TestHostFixture();
        var (deviceAId, deviceAKey) = RegisterTestDevice(fixture, "Device A");
        var (deviceBId, _) = RegisterTestDevice(fixture, "Device B");

        // Device A attempts to revoke Device B over LAN -> 403 Forbidden
        using var clientA = fixture.CreateRemoteClient(bearerToken: deviceAKey);
        var deleteResponse = await clientA.DeleteAsync($"/api/v3/devices/{deviceBId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteResponse.StatusCode);

        // Device A attempts to rename Device B over LAN -> 403 Forbidden
        var renameContent = new StringContent("{\"deviceName\":\"Hacked Name\"}", System.Text.Encoding.UTF8, "application/json");
        var renameResponse = await clientA.PutAsync($"/api/v3/devices/{deviceBId}", renameContent);
        Assert.Equal(HttpStatusCode.Forbidden, renameResponse.StatusCode);
    }

    [Fact]
    public async Task ResourceEndpoint_PublicUnauthenticatedAccessAndLruEviction()
    {
        // Public /api/v3/resources/{hash} for <Image> component loading
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient(); // Unauthenticated remote client

        var resourceStore = fixture.Factory.Services.GetRequiredService<IResourceStore>();
        var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }; // PNG header
        var hash = resourceStore.Register(imageBytes, "image/png");

        // Unauthenticated access succeeds
        var response = await remoteClient.GetAsync($"/api/v3/resources/{hash}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        var readBytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(imageBytes, readBytes);

        // Unknown hash returns 404
        var notFoundRes = await remoteClient.GetAsync("/api/v3/resources/0000000000000000000000000000000000000000000000000000000000000000");
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);
    }

    [Fact]
    public void ResourceStore_LruEvictionAndMaxCapacityProtection()
    {
        // Limit: 2 entries, max 100 bytes
        var store = new ResourceStore(maxEntries: 2, maxTotalBytes: 100);

        var data1 = Encoding.UTF8.GetBytes("Data1-content");
        var data2 = Encoding.UTF8.GetBytes("Data2-content");
        var data3 = Encoding.UTF8.GetBytes("Data3-content");

        var hash1 = store.Register(data1, "text/plain");
        var hash2 = store.Register(data2, "text/plain");

        Assert.Equal(2, store.Count);
        Assert.True(store.TryGet(hash1, out _));
        Assert.True(store.TryGet(hash2, out _));

        // Adding 3rd item evicts hash1 (least recently used)
        var hash3 = store.Register(data3, "text/plain");
        Assert.Equal(2, store.Count);
        Assert.False(store.TryGet(hash1, out _)); // hash1 evicted
        Assert.True(store.TryGet(hash2, out _));
        Assert.True(store.TryGet(hash3, out _));

        // Item exceeding maxTotalBytes (100 bytes) is rejected from cache
        var oversized = new byte[200];
        var hashOver = store.Register(oversized, "application/octet-stream");
        Assert.False(store.TryGet(hashOver, out _)); // Not stored
        Assert.Equal(2, store.Count); // Existing entries untouched
    }
}
