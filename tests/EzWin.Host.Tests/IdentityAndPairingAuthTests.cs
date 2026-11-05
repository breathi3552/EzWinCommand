using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EzWin.Host.Tests;

public class IdentityAndPairingAuthTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public IdentityAndPairingAuthTests()
    {
        _env = new TestHostEnvironment();
    }

    public void Dispose()
    {
        _env.Dispose();
    }

    private WebApplicationFactory<Program> CreateTestFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Plugins:Directory"] = _env.PluginsDir,
                    ["Plugins:DataDirectory"] = _env.DataDir,
                    ["Mdns:Enabled"] = "false" // Disable real network multicast in unit tests
                });
            });
        });
    }

    [Fact]
    public async Task Identity_GetIdentity_GeneratesAndPersists_AndSurvivesRestart()
    {
        using var factory1 = CreateTestFactory();
        var client1 = factory1.CreateClient();

        // 1. First read
        var res1 = await client1.GetAsync("/api/v3/identity");
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);
        var identity1 = await res1.Content.ReadFromJsonAsync<ServerIdentityResponse>();
        Assert.NotNull(identity1);
        Assert.False(string.IsNullOrWhiteSpace(identity1.ServerId));
        Assert.Equal("v3", identity1.ProtocolVersion);
        Assert.False(string.IsNullOrWhiteSpace(identity1.DisplayName));

        // Verify file persisted on disk
        var stateFile = Path.Combine(_env.DataDir, "state", "server_identity.json");
        Assert.True(File.Exists(stateFile));

        // 2. Restart factory and read again -> serverId should remain stable
        using var factory2 = CreateTestFactory();
        var client2 = factory2.CreateClient();

        var res2 = await client2.GetAsync("/api/v3/identity");
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        var identity2 = await res2.Content.ReadFromJsonAsync<ServerIdentityResponse>();
        Assert.NotNull(identity2);
        Assert.Equal(identity1.ServerId, identity2.ServerId);
    }

    [Fact]
    public async Task Identity_GetIdentity_ReturnsValidPortAndLanAddresses()
    {
        using var factory = CreateTestFactory();
        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/v3/identity");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var identity = await res.Content.ReadFromJsonAsync<ServerIdentityResponse>();
        Assert.NotNull(identity);
        Assert.Equal(8080, identity.Port);
        Assert.NotNull(identity.Addresses);
    }

    [Fact]
    public async Task Identity_CorruptedFile_AutomaticallyRegeneratesNewIdentity()
    {
        var stateDir = Path.Combine(_env.DataDir, "state");
        Directory.CreateDirectory(stateDir);
        var stateFile = Path.Combine(stateDir, "server_identity.json");

        // Write corrupt JSON
        await File.WriteAllTextAsync(stateFile, "{ invalid json content ... !@#$ }");

        using var factory = CreateTestFactory();
        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/v3/identity");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var identity = await res.Content.ReadFromJsonAsync<ServerIdentityResponse>();
        Assert.NotNull(identity);
        Assert.False(string.IsNullOrWhiteSpace(identity.ServerId));
        Assert.Equal("v3", identity.ProtocolVersion);
    }

    [Fact]
    public async Task Pairing_FullFlow_Succeeds_AndStoresKeyHashNotPlaintext()
    {
        using var factory = CreateTestFactory();
        var client = factory.CreateClient();

        // 1. Get identity
        var identityRes = await client.GetAsync("/api/v3/identity");
        var identity = await identityRes.Content.ReadFromJsonAsync<ServerIdentityResponse>();
        Assert.NotNull(identity);

        // 2. Client initiates pairing request (No code returned in public response)
        var pairReqRes = await client.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest
        {
            DeviceName = "Pixel 8 Pro"
        });
        Assert.Equal(HttpStatusCode.OK, pairReqRes.StatusCode);
        var pairReq = await pairReqRes.Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReq);
        Assert.False(string.IsNullOrWhiteSpace(pairReq.PairingId));
        Assert.Equal("Pixel 8 Pro", pairReq.DeviceName);
        Assert.Equal("Pending", pairReq.Status);

        // 3. Admin interface reads pending requests (contains real 4-digit code)
        var adminListRes = await client.GetAsync("/api/v3/admin/pairing/requests");
        Assert.Equal(HttpStatusCode.OK, adminListRes.StatusCode);
        var adminList = await adminListRes.Content.ReadFromJsonAsync<AdminPairingListResponse>();
        Assert.NotNull(adminList);
        var pendingItem = adminList.Requests.FirstOrDefault(r => r.PairingId == pairReq.PairingId);
        Assert.NotNull(pendingItem);
        Assert.Equal(4, pendingItem.Code.Length);
        Assert.True(pendingItem.Code.All(char.IsDigit));

        // 4. Client completes pairing with matching serverId and code
        var completeRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = identity.ServerId,
            Code = pendingItem.Code
        });
        Assert.Equal(HttpStatusCode.OK, completeRes.StatusCode);
        var completeData = await completeRes.Content.ReadFromJsonAsync<PairingCompleteResponse>();
        Assert.NotNull(completeData);
        Assert.False(string.IsNullOrWhiteSpace(completeData.DeviceId));
        Assert.False(string.IsNullOrWhiteSpace(completeData.DeviceKey));
        Assert.Equal(identity.ServerId, completeData.ServerId);

        // 5. Verify paired_devices.json contains keyHash, NOT plaintext key
        var pairedFile = Path.Combine(_env.DataDir, "state", "paired_devices.json");
        Assert.True(File.Exists(pairedFile));
        var rawJson = await File.ReadAllTextAsync(pairedFile);
        Assert.DoesNotContain(completeData.DeviceKey, rawJson);

        using var sha256 = SHA256.Create();
        var expectedHash = Convert.ToHexString(sha256.ComputeHash(Encoding.UTF8.GetBytes(completeData.DeviceKey)));
        Assert.Contains(expectedHash, rawJson, StringComparison.OrdinalIgnoreCase);

        // 6. Completing consumed pairing again should fail
        var secondComplete = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = identity.ServerId,
            Code = pendingItem.Code
        });
        Assert.False(secondComplete.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Pairing_Rejects_WhenServerIdMismatch_OrCancelled()
    {
        using var factory = CreateTestFactory();
        var client = factory.CreateClient();

        // 1. Create pairing request
        var pairReqRes = await client.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest
        {
            DeviceName = "iPad Air"
        });
        var pairReq = await pairReqRes.Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReq);

        var adminListRes = await client.GetAsync("/api/v3/admin/pairing/requests");
        var adminList = await adminListRes.Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var pendingItem = adminList!.Requests.First(r => r.PairingId == pairReq.PairingId);

        // 2. Server ID mismatch -> rejects
        var wrongServerRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = Guid.NewGuid().ToString(), // Wrong serverId
            Code = pendingItem.Code
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongServerRes.StatusCode);

        // 3. Admin cancels request
        var cancelRes = await client.PostAsync($"/api/v3/admin/pairing/requests/{pairReq.PairingId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);

        // 4. Try complete after cancellation -> rejects
        var identity = await (await client.GetAsync("/api/v3/identity")).Content.ReadFromJsonAsync<ServerIdentityResponse>();
        var completeCancelledRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = identity!.ServerId,
            Code = pendingItem.Code
        });
        Assert.False(completeCancelledRes.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Pairing_LocksOut_After5ConsecutiveFailures()
    {
        using var factory = CreateTestFactory();
        var client = factory.CreateClient();
        var identity = await (await client.GetAsync("/api/v3/identity")).Content.ReadFromJsonAsync<ServerIdentityResponse>();

        var pairReqRes = await client.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest
        {
            DeviceName = "Attacker Device"
        });
        var pairReq = await pairReqRes.Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReq);

        var adminListInitial = await (await client.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var correctCode = adminListInitial!.Requests.First(r => r.PairingId == pairReq.PairingId).Code;
        var wrongCode = correctCode == "0000" ? "0001" : "0000";

        // Submit wrong code 4 times -> 400 BadRequest
        for (int i = 0; i < 4; i++)
        {
            var failRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
            {
                PairingId = pairReq.PairingId,
                ServerId = identity!.ServerId,
                Code = wrongCode
            });
            Assert.Equal(HttpStatusCode.BadRequest, failRes.StatusCode);
        }

        // 5th attempt -> triggers 30s lockout (429 Too Many Requests or 403 Forbidden)
        var fifthRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = identity!.ServerId,
            Code = wrongCode
        });
        Assert.True(fifthRes.StatusCode == HttpStatusCode.TooManyRequests || fifthRes.StatusCode == HttpStatusCode.Forbidden);

        // Admin request inspection should reflect lockout status
        var adminList = await (await client.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var item = adminList!.Requests.First(r => r.PairingId == pairReq.PairingId);
        Assert.Equal(5, item.FailedAttempts);
        Assert.NotNull(item.LockedUntil);
        Assert.Equal("Locked", item.Status);
    }

    [Fact]
    public async Task Auth_LoopbackHasPrivilege_RemoteRequiresBearerToken_AndBlocksAdmin()
    {
        using var factory = CreateTestFactory();
        var loopbackClient = factory.CreateClient();

        // 1. Loopback client accesses protected endpoints without Bearer token -> 200 OK
        var catalogRes = await loopbackClient.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, catalogRes.StatusCode);

        // 2. Pair a remote device to get a valid deviceKey
        var identity = await (await loopbackClient.GetAsync("/api/v3/identity")).Content.ReadFromJsonAsync<ServerIdentityResponse>();
        var pairReq = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest { DeviceName = "Remote 1" }))
            .Content.ReadFromJsonAsync<PairingRequestResponse>();
        var adminList = await (await loopbackClient.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var code = adminList!.Requests.First(r => r.PairingId == pairReq!.PairingId).Code;

        var pairComplete = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq!.PairingId,
            ServerId = identity!.ServerId,
            Code = code
        })).Content.ReadFromJsonAsync<PairingCompleteResponse>();
        Assert.NotNull(pairComplete);

        // 3. Remote client without token -> 401 Unauthorized
        var remoteClient = factory.CreateClient();
        remoteClient.DefaultRequestHeaders.Add("X-EzWin-Simulated-Remote-Ip", "192.168.1.120");

        var unauthRes = await remoteClient.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        // 4. Remote client with invalid token -> 401 Unauthorized
        remoteClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-fake-key");
        var invalidAuthRes = await remoteClient.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidAuthRes.StatusCode);

        // 5. Remote client with valid Bearer token -> 200 OK for protected endpoints
        remoteClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairComplete.DeviceKey);
        var authRes = await remoteClient.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.OK, authRes.StatusCode);

        // 6. Remote client tries to access /api/v3/admin/* -> 403 Forbidden even with valid deviceKey
        var adminBlockedRes = await remoteClient.GetAsync("/api/v3/admin/plugins");
        Assert.Equal(HttpStatusCode.Forbidden, adminBlockedRes.StatusCode);
    }

    [Fact]
    public async Task Devices_ManagementAndRevocation_TerminatesSseConnectionImmediately()
    {
        using var factory = CreateTestFactory();
        var loopbackClient = factory.CreateClient();
        var identity = await (await loopbackClient.GetAsync("/api/v3/identity")).Content.ReadFromJsonAsync<ServerIdentityResponse>();

        // Pair Device A
        var pairReqA = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest { DeviceName = "Phone A" }))
            .Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReqA);
        var listA = await (await loopbackClient.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var codeA = listA!.Requests.First(r => r.PairingId == pairReqA.PairingId).Code;
        var deviceA = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReqA.PairingId,
            ServerId = identity!.ServerId,
            Code = codeA
        })).Content.ReadFromJsonAsync<PairingCompleteResponse>();

        // Pair Device B
        var pairReqB = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest { DeviceName = "Phone B" }))
            .Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReqB);
        var listB = await (await loopbackClient.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var codeB = listB!.Requests.First(r => r.PairingId == pairReqB.PairingId).Code;
        var deviceB = await (await loopbackClient.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReqB.PairingId,
            ServerId = identity.ServerId,
            Code = codeB
        })).Content.ReadFromJsonAsync<PairingCompleteResponse>();

        // 1. Device list from remote Phone A: Device A isCurrent == true, Device B isCurrent == false
        var clientA = factory.CreateClient();
        clientA.DefaultRequestHeaders.Add("X-EzWin-Simulated-Remote-Ip", "192.168.1.51");
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", deviceA!.DeviceKey);

        var devicesRes = await clientA.GetAsync("/api/v3/devices");
        Assert.Equal(HttpStatusCode.OK, devicesRes.StatusCode);
        var devicesList = await devicesRes.Content.ReadFromJsonAsync<DeviceListResponse>();
        Assert.NotNull(devicesList);
        Assert.Equal(2, devicesList.Devices.Count);

        var itemA = devicesList.Devices.First(d => d.DeviceId == deviceA.DeviceId);
        var itemB = devicesList.Devices.First(d => d.DeviceId == deviceB!.DeviceId);
        Assert.True(itemA.IsCurrent);
        Assert.False(itemB.IsCurrent);
        Assert.Equal("Phone A", itemA.DeviceName);

        // 2. Rename Device A
        var renameRes = await clientA.PutAsJsonAsync($"/api/v3/devices/{deviceA.DeviceId}", new UpdateDeviceRequest
        {
            DeviceName = "Renamed Phone A"
        });
        Assert.Equal(HttpStatusCode.OK, renameRes.StatusCode);

        var verifyRenameList = await (await clientA.GetAsync("/api/v3/devices")).Content.ReadFromJsonAsync<DeviceListResponse>();
        Assert.Equal("Renamed Phone A", verifyRenameList!.Devices.First(d => d.DeviceId == deviceA.DeviceId).DeviceName);

        // 3. Connect SSE for Device A and Device B
        var clientB = factory.CreateClient();
        clientB.DefaultRequestHeaders.Add("X-EzWin-Simulated-Remote-Ip", "192.168.1.52");
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", deviceB!.DeviceKey);

        using var ctsA = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var sseStreamReqA = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        var sseRespA = await clientA.SendAsync(sseStreamReqA, HttpCompletionOption.ResponseHeadersRead, ctsA.Token);
        Assert.Equal(HttpStatusCode.OK, sseRespA.StatusCode);
        var streamA = await sseRespA.Content.ReadAsStreamAsync(ctsA.Token);
        using var readerA = new StreamReader(streamA, Encoding.UTF8);

        using var ctsB = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var sseStreamReqB = new HttpRequestMessage(HttpMethod.Get, "/api/v3/events");
        var sseRespB = await clientB.SendAsync(sseStreamReqB, HttpCompletionOption.ResponseHeadersRead, ctsB.Token);
        Assert.Equal(HttpStatusCode.OK, sseRespB.StatusCode);
        var streamB = await sseRespB.Content.ReadAsStreamAsync(ctsB.Token);
        using var readerB = new StreamReader(streamB, Encoding.UTF8);

        // 4. Revoke Device A via DELETE /api/v3/devices/{deviceId}
        var revokeRes = await loopbackClient.DeleteAsync($"/api/v3/devices/{deviceA.DeviceId}");
        Assert.Equal(HttpStatusCode.OK, revokeRes.StatusCode);

        // 5. Subsequent request from Device A must immediately return 401 Unauthorized
        var revokedAuthRes = await clientA.GetAsync("/api/v3/catalog");
        Assert.Equal(HttpStatusCode.Unauthorized, revokedAuthRes.StatusCode);

        // 6. Device A's SSE stream must be terminated (Read returns null / EndOfStream)
        // Read with timeout
        var readTaskA = readerA.ReadLineAsync(ctsA.Token).AsTask();
        var completedTaskA = await Task.WhenAny(readTaskA, Task.Delay(2000));
        Assert.Same(readTaskA, completedTaskA);
        var lineA = await readTaskA;
        Assert.Null(lineA); // End of stream!

        // 7. Device B's SSE stream must still be alive and receive broadcasts!
        var stateHub = factory.Services.GetRequiredService<IStateHub>();
        stateHub.PublishState("test.plugin-a", new { test = "live" });

        var readTaskB = readerB.ReadLineAsync(ctsB.Token).AsTask();
        var completedTaskB = await Task.WhenAny(readTaskB, Task.Delay(2000));
        Assert.Same(readTaskB, completedTaskB);
        var lineB = await readTaskB;
        Assert.NotNull(lineB); // Still receiving events!
    }

    [Fact]
    public async Task Pairing_Expires_WhenTtlExceeded()
    {
        // Factory configured with 1s pairing timeout
        using var shortTimeoutFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Plugins:Directory"] = _env.PluginsDir,
                    ["Plugins:DataDirectory"] = _env.DataDir,
                    ["Auth:PairingTimeoutSeconds"] = "1",
                    ["Mdns:Enabled"] = "false"
                });
            });
        });

        var client = shortTimeoutFactory.CreateClient();
        var identity = await (await client.GetAsync("/api/v3/identity")).Content.ReadFromJsonAsync<ServerIdentityResponse>();

        var pairReq = await (await client.PostAsJsonAsync("/api/v3/pairing/request", new PairingRequest { DeviceName = "Expiring Phone" }))
            .Content.ReadFromJsonAsync<PairingRequestResponse>();
        Assert.NotNull(pairReq);

        var adminList = await (await client.GetAsync("/api/v3/admin/pairing/requests")).Content.ReadFromJsonAsync<AdminPairingListResponse>();
        var code = adminList!.Requests.First(r => r.PairingId == pairReq.PairingId).Code;

        // Wait for session to expire (> 1s)
        await Task.Delay(1200);

        var completeRes = await client.PostAsJsonAsync("/api/v3/pairing/complete", new PairingCompleteRequest
        {
            PairingId = pairReq.PairingId,
            ServerId = identity!.ServerId,
            Code = code
        });

        Assert.Equal(HttpStatusCode.BadRequest, completeRes.StatusCode);
    }

    [Fact]
    public void MdnsAdvertiser_LanInterfaceFiltering_ExcludesLoopbackAndVirtualAdapters()
    {
        var validIps = Discovery.MdnsAdvertiser.GetValidLanIPv4Addresses();
        foreach (var ip in validIps)
        {
            Assert.False(System.Net.IPAddress.IsLoopback(ip));
            var bytes = ip.GetAddressBytes();
            Assert.False(bytes[0] == 169 && bytes[1] == 254); // Not APIPA
            Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, ip.AddressFamily);
        }
    }
}
