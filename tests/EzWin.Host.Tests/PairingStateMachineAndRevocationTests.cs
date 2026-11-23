using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EzWin.Host.Auth;
using EzWin.Host.Devices;
using EzWin.Host.Identity;
using EzWin.Host.State;
using EzWin.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace EzWin.Host.Tests;

public class PairingStateMachineAndRevocationTests
{
    [Fact]
    public async Task PairingRequest_GeneratesStrictFourDigitCode_HiddenFromRemoteResponse()
    {
        // PAIR-01, PAIR-03, PAIR-04: Code is 4 ASCII digits, plaintext only accessible via loopback admin
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient();
        using var loopbackClient = fixture.CreateLoopbackClient();

        // 1. Remote client initiates pairing
        var payload = new { deviceName = "Android Pixel 8" };
        var reqContent = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var res = await remoteClient.PostAsync("/api/v3/pairing/request", reqContent);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        var json = JsonNode.Parse(body);
        Assert.NotNull(json);
        var pairingId = json["pairingId"]?.ToString();
        Assert.False(string.IsNullOrWhiteSpace(pairingId));
        Assert.Equal("Pending", json["status"]?.ToString());

        // CRITICAL (PAIR-03): Remote response MUST NOT leak plaintext code!
        Assert.Null(json["code"]);

        // 2. Loopback admin endpoint can view requests including 4-digit code
        var adminRes = await loopbackClient.GetAsync("/api/v3/admin/pairing/requests");
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
        var adminBody = await adminRes.Content.ReadAsStringAsync();
        var adminResp = JsonSerializer.Deserialize<AdminPairingListResponse>(adminBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var adminList = adminResp?.Requests;

        Assert.NotNull(adminList);
        var match = adminList.FirstOrDefault(r => r.PairingId == pairingId);
        Assert.NotNull(match);
        Assert.Matches(@"^\d{4}$", match.Code);
    }

    [Fact]
    public void PairingCode_BroadcastOnlyToLoopbackSubscribers_NeverToRemote()
    {
        // PAIR-03: pairing.code_generated must be loopbackOnly: true
        var stateHub = new StateHub(
            Options.Create(new StateHubOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<StateHub>.Instance);

        var mockLoopbackResponse = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        mockLoopbackResponse.Body = new MemoryStream();

        var mockRemoteResponse = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        mockRemoteResponse.Body = new MemoryStream();

        using var loopbackCts = new CancellationTokenSource();
        using var remoteCts = new CancellationTokenSource();

        var loopbackSubTask = stateHub.SubscribeAsync(mockLoopbackResponse, null, null, isLoopbackManagement: true, loopbackCts.Token);
        var remoteSubTask = stateHub.SubscribeAsync(mockRemoteResponse, null, null, isLoopbackManagement: false, remoteCts.Token);

        // Broadcast loopbackOnly pairing code
        stateHub.BroadcastEvent("pairing.code_generated", new
        {
            pairingId = "pair-123",
            code = "9988"
        }, loopbackOnly: true);

        // Give channel dispatch a brief moment
        Thread.Sleep(50);

        loopbackCts.Cancel();
        remoteCts.Cancel();

        mockLoopbackResponse.Body.Seek(0, SeekOrigin.Begin);
        using var loopbackReader = new StreamReader(mockLoopbackResponse.Body);
        var loopbackText = loopbackReader.ReadToEnd();

        mockRemoteResponse.Body.Seek(0, SeekOrigin.Begin);
        using var remoteReader = new StreamReader(mockRemoteResponse.Body);
        var remoteText = remoteReader.ReadToEnd();

        Assert.Contains("pairing.code_generated", loopbackText);
        Assert.Contains("9988", loopbackText);

        Assert.DoesNotContain("pairing.code_generated", remoteText);
        Assert.DoesNotContain("9988", remoteText);
    }

    [Fact]
    public async Task AntiBruteForce_FiveWrongCodesLocksPairing_Returns429TooManyRequests()
    {
        // PAIR-08: 5 failed attempts trigger lockout (HTTP 429 Too Many Requests)
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient();
        using var loopbackClient = fixture.CreateLoopbackClient();

        // 1. Create pairing request
        var reqContent = new StringContent(JsonSerializer.Serialize(new { deviceName = "Hacker Device" }), Encoding.UTF8, "application/json");
        var createRes = await remoteClient.PostAsync("/api/v3/pairing/request", reqContent);
        var createJson = JsonNode.Parse(await createRes.Content.ReadAsStringAsync());
        var pairingId = createJson!["pairingId"]!.ToString();

        // Get serverId
        var identityRes = await remoteClient.GetAsync("/api/v3/identity");
        var idJson = JsonNode.Parse(await identityRes.Content.ReadAsStringAsync());
        var serverId = idJson!["serverId"]!.ToString();

        // 2. Submit wrong code 4 times -> 400 Bad Request
        for (int i = 1; i <= 4; i++)
        {
            var wrongPayload = new { pairingId, serverId, code = "0000" };
            var wrongContent = new StringContent(JsonSerializer.Serialize(wrongPayload), Encoding.UTF8, "application/json");
            var wrongRes = await remoteClient.PostAsync("/api/v3/pairing/complete", wrongContent);
            Assert.Equal(HttpStatusCode.BadRequest, wrongRes.StatusCode);
        }

        // 3. 5th wrong attempt triggers lockout -> 429 Too Many Requests
        var fifthPayload = new { pairingId, serverId, code = "0000" };
        var fifthContent = new StringContent(JsonSerializer.Serialize(fifthPayload), Encoding.UTF8, "application/json");
        var fifthRes = await remoteClient.PostAsync("/api/v3/pairing/complete", fifthContent);

        Assert.Equal((HttpStatusCode)429, fifthRes.StatusCode);

        // 4. Subsequent attempt while locked also returns 429
        var lockedRes = await remoteClient.PostAsync("/api/v3/pairing/complete", fifthContent);
        Assert.Equal((HttpStatusCode)429, lockedRes.StatusCode);
    }

    [Fact]
    public async Task PairingCancellation_PreventsCompletionEvenWithCorrectCode()
    {
        // PAIR-10: Pending and Locked requests can be cancelled; cancelled requests cannot be completed
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient();
        using var loopbackClient = fixture.CreateLoopbackClient();

        var createRes = await remoteClient.PostAsync("/api/v3/pairing/request",
            new StringContent("{\"deviceName\":\"TestPhone\"}", Encoding.UTF8, "application/json"));
        var pairingId = JsonNode.Parse(await createRes.Content.ReadAsStringAsync())!["pairingId"]!.ToString();

        var adminListRes = await loopbackClient.GetAsync("/api/v3/admin/pairing/requests");
        var adminResp = JsonSerializer.Deserialize<AdminPairingListResponse>(await adminListRes.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var correctCode = adminResp!.Requests.First(r => r.PairingId == pairingId).Code;

        var serverId = JsonNode.Parse(await (await remoteClient.GetAsync("/api/v3/identity")).Content.ReadAsStringAsync())!["serverId"]!.ToString();

        // Act: Cancel request from loopback admin
        var cancelRes = await loopbackClient.PostAsync($"/api/v3/admin/pairing/requests/{pairingId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);

        // Act: Try to complete with correct code -> Rejected
        var completeRes = await remoteClient.PostAsync("/api/v3/pairing/complete",
            new StringContent(JsonSerializer.Serialize(new { pairingId, serverId, code = correctCode }), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, completeRes.StatusCode);
    }

    [Fact]
    public async Task SuccessfulPairing_IssuesUniqueBearerToken_SecondUseRejected()
    {
        // PAIR-07, PAIR-11: Successful pairing issues Device Key, becomes consumed, second submit fails
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient();
        using var loopbackClient = fixture.CreateLoopbackClient();

        var createRes = await remoteClient.PostAsync("/api/v3/pairing/request",
            new StringContent("{\"deviceName\":\"Legit Device\"}", Encoding.UTF8, "application/json"));
        var pairingId = JsonNode.Parse(await createRes.Content.ReadAsStringAsync())!["pairingId"]!.ToString();

        var adminListRes = await loopbackClient.GetAsync("/api/v3/admin/pairing/requests");
        var adminResp = JsonSerializer.Deserialize<AdminPairingListResponse>(await adminListRes.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var correctCode = adminResp!.Requests.First(r => r.PairingId == pairingId).Code;

        var serverId = JsonNode.Parse(await (await remoteClient.GetAsync("/api/v3/identity")).Content.ReadAsStringAsync())!["serverId"]!.ToString();

        // 1. Submit correct code
        var completeRes = await remoteClient.PostAsync("/api/v3/pairing/complete",
            new StringContent(JsonSerializer.Serialize(new { pairingId, serverId, code = correctCode }), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, completeRes.StatusCode);

        var tokenJson = JsonNode.Parse(await completeRes.Content.ReadAsStringAsync())!;
        var deviceId = tokenJson["deviceId"]?.ToString();
        var deviceKey = tokenJson["deviceKey"]?.ToString();

        Assert.False(string.IsNullOrWhiteSpace(deviceId));
        Assert.False(string.IsNullOrWhiteSpace(deviceKey));

        // 2. Second attempt with same code fails (consumed)
        var secondRes = await remoteClient.PostAsync("/api/v3/pairing/complete",
            new StringContent(JsonSerializer.Serialize(new { pairingId, serverId, code = correctCode }), Encoding.UTF8, "application/json"));
        Assert.True(secondRes.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound);

        // 3. New token grants access to control plane
        using var authenticatedClient = fixture.CreateRemoteClient(bearerToken: deviceKey);
        var stateRes = await authenticatedClient.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
    }

    [Fact]
    public async Task DeviceRevocation_TerminatesActiveSseStream_AndInvalidatesFutureRequests()
    {
        // DEV-04, DEV-10, PAIR-16, HOST-05: Revoking Device A terminates its active SSE stream;
        // Device B remains connected and untouched; Device A's future requests return 401
        using var fixture = new TestHostFixture();
        using var remoteClient = fixture.CreateRemoteClient();
        using var loopbackClient = fixture.CreateLoopbackClient();

        // Pair Device A
        var pairingA = await PairNewDeviceAsync(remoteClient, loopbackClient, "Device A");
        // Pair Device B
        var pairingB = await PairNewDeviceAsync(remoteClient, loopbackClient, "Device B");

        var stateHub = fixture.Factory.Services.GetRequiredService<IStateHub>();

        // Set up active SSE stream simulation for Device A and Device B
        var sseContextA = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        sseContextA.Body = new MemoryStream();
        using var ctsA = new CancellationTokenSource();

        var sseContextB = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        sseContextB.Body = new MemoryStream();
        using var ctsB = new CancellationTokenSource();

        var streamTaskA = stateHub.SubscribeAsync(sseContextA, null, pairingA.DeviceId, isLoopbackManagement: false, ctsA.Token);
        var streamTaskB = stateHub.SubscribeAsync(sseContextB, null, pairingB.DeviceId, isLoopbackManagement: false, ctsB.Token);

        // Act: Revoke Device A from loopback admin
        var deleteRes = await loopbackClient.DeleteAsync($"/api/v3/devices/{pairingA.DeviceId}");
        Assert.Equal(HttpStatusCode.OK, deleteRes.StatusCode);

        // Assert: Stream A terminates promptly (within 500ms) because DisconnectDevice was triggered
        var completedTask = await Task.WhenAny(streamTaskA, Task.Delay(500));
        Assert.Same(streamTaskA, completedTask);

        // Assert: Stream B remains running and unaffected
        Assert.False(streamTaskB.IsCompleted);

        // Clean up stream B
        ctsB.Cancel();
        await streamTaskB;

        // Assert: Device A's credentials immediately return 401 Unauthorized
        using var revokedClientA = fixture.CreateRemoteClient(bearerToken: pairingA.DeviceKey);
        var postRevokeRes = await revokedClientA.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.Unauthorized, postRevokeRes.StatusCode);

        // Assert: Device B's credentials remain valid (200 OK)
        using var validClientB = fixture.CreateRemoteClient(bearerToken: pairingB.DeviceKey);
        var validResB = await validClientB.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, validResB.StatusCode);
    }

    private static async Task<(string DeviceId, string DeviceKey)> PairNewDeviceAsync(
        HttpClient remoteClient, HttpClient loopbackClient, string deviceName)
    {
        var createRes = await remoteClient.PostAsync("/api/v3/pairing/request",
            new StringContent(JsonSerializer.Serialize(new { deviceName }), Encoding.UTF8, "application/json"));
        var pairingId = JsonNode.Parse(await createRes.Content.ReadAsStringAsync())!["pairingId"]!.ToString();

        var adminListRes = await loopbackClient.GetAsync("/api/v3/admin/pairing/requests");
        var adminResp = JsonSerializer.Deserialize<AdminPairingListResponse>(await adminListRes.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var correctCode = adminResp!.Requests.First(r => r.PairingId == pairingId).Code;

        var serverId = JsonNode.Parse(await (await remoteClient.GetAsync("/api/v3/identity")).Content.ReadAsStringAsync())!["serverId"]!.ToString();

        var completeRes = await remoteClient.PostAsync("/api/v3/pairing/complete",
            new StringContent(JsonSerializer.Serialize(new { pairingId, serverId, code = correctCode }), Encoding.UTF8, "application/json"));
        var tokenJson = JsonNode.Parse(await completeRes.Content.ReadAsStringAsync())!;

        return (tokenJson["deviceId"]!.ToString(), tokenJson["deviceKey"]!.ToString());
    }
}
