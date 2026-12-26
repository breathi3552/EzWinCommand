using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit;

namespace EzWin.Host.Tests;

public class PairingStateMachineAndRevocationTests
{
    [Fact]
    public async Task PairingRequestIsNotADeviceAndOnlyDesktopReceivesItsInvalidation()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var existing = await PairingHttp.PairAsync(unpaired, desktop, "Existing phone");
        using var mobile = host.CreateRemoteClient(existing.Key);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var desktopEvents = await HostEvents.OpenAsync(desktop, deadline.Token);
        using var mobileEvents = await HostEvents.OpenAsync(mobile, deadline.Token);

        var pending = await PairingHttp.BeginAsync(unpaired, "New tablet");
        Assert.Equal("Pending", pending["status"]!.GetValue<string>());
        Assert.False(pending.AsObject().ContainsKey("code"));
        Assert.False(pending.AsObject().ContainsKey("deviceKey"));
        var id = pending["pairingId"]!.GetValue<string>();
        var notice = await desktopEvents.ReadUntilAsync("pairing.code_generated", deadline.Token);
        Assert.Equal(id, notice.Payload["pairingId"]!.GetValue<string>());
        Assert.Single(notice.Payload.AsObject());
        var ticket = await PairingHttp.ReadTicketAsync(desktop, unpaired, id);
        Assert.True(Regex.IsMatch(ticket.Code, "^[0-9]{4}$"), "The PC must show a four-digit code.");
        Assert.Equal(existing.Id, Assert.Single(await PairingHttp.ListAsync(desktop))!["deviceId"]!.GetValue<string>());

        using var barrier = await desktop.PluginCommandAsync("sample.plugin-a", "publish", """{"status":"after pairing"}""");
        barrier.EnsureSuccessStatusCode();
        Assert.Equal("state_changed", (await mobileEvents.ReadAsync(deadline.Token))?.Type);
    }

    [Fact]
    public async Task FailedVerificationLocksTheRequestEvenForTheCorrectCode()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var mobile = host.CreateRemoteClient();
        var ticket = await PairingHttp.RequestAsync(mobile, desktop, "Unknown tablet");
        var wrongCode = ticket.Code == "0000" ? "0001" : "0000";

        for (var failed = 1; failed <= 5; failed++)
        {
            using var response = await PairingHttp.CompleteAsync(mobile, ticket with { Code = wrongCode });
            var error = await response.JsonAsync(failed == 5 ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadRequest);
            Assert.Equal(failed, error["failedAttempts"]!.GetValue<int>());
        }
        using var locked = await PairingHttp.CompleteAsync(mobile, ticket);
        var rejection = await locked.JsonAsync(HttpStatusCode.TooManyRequests);
        Assert.NotNull(rejection["lockedUntil"]);
        Assert.Empty(await PairingHttp.ListAsync(desktop));
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("pairingId")]
    [InlineData("requestId")]
    public async Task CancellationPreventsOnlyTheSelectedRequestFromAuthorizing(string route)
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var mobile = host.CreateRemoteClient();
        var existing = await PairingHttp.PairAsync(mobile, desktop, "Phone");
        var selected = await PairingHttp.RequestAsync(mobile, desktop, "Phone");
        var other = await PairingHttp.RequestAsync(mobile, desktop, "Phone");
        using var cancel = route == "desktop"
            ? await desktop.PostAsync($"/api/v3/admin/pairing/requests/{selected.Id}/cancel", null)
            : await mobile.PostAsJsonAsync("/api/v3/pairing/cancel", new Dictionary<string, string> { [route] = selected.Id });
        cancel.EnsureSuccessStatusCode();

        using var rejected = await PairingHttp.CompleteAsync(mobile, selected);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var authorized = host.CreateRemoteClient(existing.Key);
        Assert.Equal(existing.Id, Assert.Single(await PairingHttp.ListAsync(authorized))!["deviceId"]!.GetValue<string>());

        var next = await PairingHttp.FinishAsync(mobile, other);
        var remaining = await PairingHttp.ListAsync(desktop);
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, row => row!["deviceId"]!.GetValue<string>() == next.Id);
    }

    [Fact]
    public async Task AnExpiredRequestCannotAuthorizeEvenWithItsValidCode()
    {
        using var host = new TestHostFixture(new Dictionary<string, string?> { ["Auth:PairingTimeoutSeconds"] = "2" });
        using var desktop = host.CreateLoopbackClient();
        using var mobile = host.CreateRemoteClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var changes = await HostEvents.OpenAsync(desktop, deadline.Token);
        var ticket = await PairingHttp.RequestAsync(mobile, desktop, "Expiring tablet");
        var expired = await changes.ReadUntilAsync("pairing.expired", deadline.Token);
        Assert.Equal(ticket.Id, expired.Payload["pairingId"]!.GetValue<string>());

        using var completion = await PairingHttp.CompleteAsync(mobile, ticket);
        Assert.Equal(HttpStatusCode.BadRequest, completion.StatusCode);
        Assert.Empty(await PairingHttp.ListAsync(desktop));
    }

    [Fact]
    public async Task PairingRequiresTheCorrectServerAndItsSingleUseCredentialSurvivesRestart()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var ticket = await PairingHttp.RequestAsync(unpaired, desktop, "Phone");
        using var wrongHost = await PairingHttp.CompleteAsync(unpaired, ticket with { ServerId = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.BadRequest, wrongHost.StatusCode);
        Assert.Empty(await PairingHttp.ListAsync(desktop));

        var device = await PairingHttp.FinishAsync(unpaired, ticket);
        using var replay = await PairingHttp.CompleteAsync(unpaired, ticket);
        Assert.Equal(HttpStatusCode.NotFound, replay.StatusCode);

        host.Restart();
        using var restored = host.CreateRemoteClient(device.Key);
        Assert.Equal(ticket.ServerId, await PairingHttp.IdentityAsync(restored));
        var row = Assert.Single(await PairingHttp.ListAsync(restored))!;
        Assert.Equal(device.Id, row["deviceId"]!.GetValue<string>());
        Assert.True(row["isCurrent"]!.GetValue<bool>());
    }

    [Fact]
    public async Task FailedDeviceWriteLeavesNoRelationshipAndTheOriginalCodeCanBeRetried()
    {
        using var host = new TestHostFixture();
        using var desktop = host.CreateLoopbackClient();
        using var mobile = host.CreateRemoteClient();
        var ticket = await PairingHttp.RequestAsync(mobile, desktop, "Phone");
        // A real filesystem error on replacement, including on filesystems that permit unlinking open files.
        var devicesFile = Path.Combine(host.TempDataRoot, "state", "paired_devices.json");
        File.Move(devicesFile, devicesFile + ".saved");
        Directory.CreateDirectory(devicesFile);
        try
        {
            using var response = await PairingHttp.CompleteAsync(mobile, ticket);
            var failure = await response.JsonAsync(HttpStatusCode.ServiceUnavailable);
            Assert.False(failure.AsObject().ContainsKey("deviceKey"));
            Assert.Empty(await PairingHttp.ListAsync(desktop));
        }
        finally
        {
            Directory.Delete(devicesFile);
            File.Move(devicesFile + ".saved", devicesFile);
        }

        var device = await PairingHttp.FinishAsync(mobile, ticket);
        using var authenticated = host.CreateRemoteClient(device.Key);
        Assert.Equal(device.Id, Assert.Single(await PairingHttp.ListAsync(authenticated))!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task RevocationTerminatesOnlyTheSelectedDevicesActiveEventStreamAndFutureRequests()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var desktop = host.CreateLoopbackClient();
        using var unpaired = host.CreateRemoteClient();
        var a = await PairingHttp.PairAsync(unpaired, desktop, "Phone");
        var b = await PairingHttp.PairAsync(unpaired, desktop, "Phone");
        using var phone = host.CreateRemoteClient(a.Key);
        using var tablet = host.CreateRemoteClient(b.Key);
        var localRows = await PairingHttp.ListAsync(desktop);
        Assert.Equal(2, localRows.Count);
        Assert.All(localRows, row =>
        {
            Assert.Equal("Phone", row!["deviceName"]!.GetValue<string>());
            Assert.False(row["isCurrent"]!.GetValue<bool>());
        });
        Assert.Equal(b.Id, Assert.Single(await PairingHttp.ListAsync(tablet),
            row => row!["isCurrent"]!.GetValue<bool>())!["deviceId"]!.GetValue<string>());
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var phoneEvents = await HostEvents.OpenAsync(phone, deadline.Token);
        using var tabletEvents = await HostEvents.OpenAsync(tablet, deadline.Token);
        using var before = await desktop.PluginCommandAsync("sample.plugin-a", "publish", """{"step":1}""");
        before.EnsureSuccessStatusCode();
        Assert.Equal("state_changed", (await phoneEvents.ReadAsync(deadline.Token))?.Type);
        Assert.Equal("state_changed", (await tabletEvents.ReadAsync(deadline.Token))?.Type);

        using var revoked = await tablet.DeleteAsync($"/api/v3/devices/{a.Id}", deadline.Token);
        revoked.EnsureSuccessStatusCode();
        Assert.Null(await phoneEvents.ReadAsync(deadline.Token));
        using var denied = await phone.GetAsync("/api/v3/state", deadline.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var after = await desktop.PluginCommandAsync("sample.plugin-a", "publish", """{"step":2}""");
        after.EnsureSuccessStatusCode();
        var update = await tabletEvents.ReadUntilAsync("state_changed", deadline.Token);
        Assert.Equal(2, update.Payload["state"]!["step"]!.GetValue<int>());
        Assert.Equal(b.Id, Assert.Single(await PairingHttp.ListAsync(tablet))!["deviceId"]!.GetValue<string>());

        host.Restart();
        using var replaced = host.CreateRemoteClient(a.Key);
        using var stillDenied = await replaced.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.Unauthorized, stillDenied.StatusCode);
    }
}

internal static class PairingHttp
{
    internal sealed record Ticket(string Id, string ServerId, string Code);
    internal sealed record Device(string Id, string Key);

    public static async Task<JsonNode> BeginAsync(HttpClient mobile, string name)
    {
        using var started = await mobile.PostAsJsonAsync("/api/v3/pairing/request", new { deviceName = name });
        return await started.JsonAsync();
    }

    public static async Task<string> IdentityAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonNode>("/api/v3/identity"))!["serverId"]!.GetValue<string>();

    public static async Task<JsonArray> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonNode>("/api/v3/devices"))!["devices"]!.AsArray();

    public static async Task<Ticket> ReadTicketAsync(HttpClient desktop, HttpClient mobile, string id)
    {
        var requests = (await desktop.GetFromJsonAsync<JsonNode>("/api/v3/admin/pairing/requests"))!["requests"]!.AsArray();
        var request = requests.Single(row => row!["pairingId"]!.GetValue<string>() == id)!;
        return new Ticket(id, await IdentityAsync(mobile), request["code"]!.GetValue<string>());
    }

    public static async Task<Ticket> RequestAsync(HttpClient mobile, HttpClient desktop, string name) =>
        await ReadTicketAsync(desktop, mobile, (await BeginAsync(mobile, name))["pairingId"]!.GetValue<string>());

    public static Task<HttpResponseMessage> CompleteAsync(HttpClient mobile, Ticket ticket) =>
        mobile.PostAsJsonAsync("/api/v3/pairing/complete", new { pairingId = ticket.Id, ticket.ServerId, ticket.Code });

    public static async Task<Device> FinishAsync(HttpClient mobile, Ticket ticket)
    {
        using var response = await CompleteAsync(mobile, ticket);
        var result = await response.JsonAsync();
        var key = result["deviceKey"]?.GetValue<string>();
        Assert.True(!string.IsNullOrWhiteSpace(key), "Successful pairing must issue a bearer credential.");
        return new Device(result["deviceId"]!.GetValue<string>(), key!);
    }

    public static async Task<Device> PairAsync(HttpClient mobile, HttpClient desktop, string name) =>
        await FinishAsync(mobile, await RequestAsync(mobile, desktop, name));
}
