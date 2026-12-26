using System.Net;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using Xunit;

namespace EzWin.Desktop.Tests;

public class DevicePairingAndManagementLifecycleTests
{
    private const string Pairing = "/api/v3/admin/pairing/requests";
    private const string Devices = "/api/v3/devices";
    private const string PairedPhone = """{"devices":[{"deviceId":"phone-7","deviceName":"Travel phone"}]}""";

    [Fact]
    public async Task PairingNotificationShowsCodeFromLocalSnapshotNotFromTheEvent()
    {
        using var host = new HostBoundary();
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        await stream.Reading;
        Assert.False(window.IsPairingBannerVisible);
        Assert.Empty(window.Pairing.PairedDevices);

        OfferPairing(host);
        stream.Send("pairing.code_generated", """{"pairingId":"request-7"}""");
        await stream.AfterFramesAsync();

        Assert.True(window.IsPairingBannerVisible);
        Assert.Contains("Travel phone", window.PairingBannerText);
        Assert.Contains("配对请求 ID：request-7", window.PairingBannerText);
        Assert.Contains("0123", window.PairingBannerText);
        Assert.InRange(window.Pairing.RemainingSeconds, 1, 300);
        Assert.Empty(window.Pairing.PairedDevices);

        stream.Send("pairing.failed", """{"pairingId":"request-7","remainingAttempts":3}""");
        await stream.AfterFramesAsync();
        Assert.Contains("剩余尝试次数：3", window.Pairing.StatusMessage);
        Assert.True(window.IsPairingBannerVisible);
    }

    [Theory]
    [InlineData("pairing.locked", "锁定")]
    [InlineData("pairing.expired", "过期")]
    [InlineData("pairing.cancelled", "取消")]
    [InlineData("pairing.succeeded", "成功")]
    public async Task PairingEndOrLockHidesCodeAndOnlySuccessAddsADevice(string eventType, string status)
    {
        using var host = new HostBoundary();
        OfferPairing(host);
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        await stream.Reading;
        Assert.True(window.IsPairingBannerVisible);

        if (eventType == "pairing.succeeded") host.Get(Devices, PairedPhone);
        var lockedUntil = DateTimeOffset.UtcNow.AddMinutes(2);
        stream.Send(eventType, $$"""{"pairingId":"request-7","lockedUntil":"{{lockedUntil:O}}"}""");
        await stream.AfterFramesAsync();

        Assert.False(window.IsPairingBannerVisible);
        Assert.Null(window.Pairing.CurrentPairingCode);
        Assert.Contains(status, window.Pairing.StatusMessage);
        if (eventType == "pairing.succeeded") Assert.Equal("Travel phone", Assert.Single(window.Pairing.PairedDevices).DeviceName);
        else Assert.Empty(window.Pairing.PairedDevices);
    }

    [Fact]
    public async Task CancelTargetsTheSelectedRequestWithoutAffectingExistingAuthorization()
    {
        const string cancel = Pairing + "/request-7/cancel";
        using var host = new HostBoundary();
        var expiry = DateTimeOffset.UtcNow.AddMinutes(5);
        host.Get(Pairing, $$"""
            {"requests":[
                {"pairingId":"request-7","deviceName":"Travel phone","code":"0123","status":"Pending","expiresAt":"{{expiry:O}}"},
                {"pairingId":"request-8","deviceName":"Travel phone","code":"0987","status":"Pending","expiresAt":"{{expiry:O}}"}
            ]}
            """);
        host.Get(Devices, PairedPhone);
        host.Reply(HttpMethod.Post, cancel, """{"message":"Host could not cancel request"}""", HttpStatusCode.Conflict);
        using var pairing = new DevicePairingViewModel(host.Client);
        await pairing.InitializeAsync();

        await pairing.CancelSelectedPairingRequestAsync();
        Assert.True(pairing.HasActivePairing);
        Assert.Contains("Host could not cancel request", pairing.StatusMessage);

        host.Reply(HttpMethod.Post, cancel, "{}");
        await pairing.CancelSelectedPairingRequestAsync();
        Assert.Equal("request-8", pairing.CurrentPairingRequestId);
        Assert.Equal("0987", pairing.CurrentPairingCode);
        Assert.Equal("phone-7", Assert.Single(pairing.PairedDevices).DeviceId);
        Assert.Equal(2, host.Requests(HttpMethod.Post, cancel).Count());
    }

    [Fact]
    public async Task RenameAndRevokeUseDeviceIdAndRefreshTheHostList()
    {
        const string phone = Devices + "/phone-7";
        using var host = new HostBoundary();
        host.Get(Devices, """
            {"devices":[
                {"deviceId":"phone-7","deviceName":"Travel phone"},
                {"deviceId":"phone-8","deviceName":"Travel phone"}
            ]}
            """);
        using var pairing = new DevicePairingViewModel(host.Client);
        await pairing.InitializeAsync();
        Assert.Equal(2, pairing.PairedDevices.Count);

        host.Route(HttpMethod.Put, phone, _ =>
        {
            host.Get(Devices, """
                {"devices":[
                    {"deviceId":"phone-7","deviceName":"Work phone"},
                    {"deviceId":"phone-8","deviceName":"Travel phone"}
                ]}
                """);
            return Task.FromResult(HostBoundary.Json("""{"deviceId":"phone-7","deviceName":"Work phone"}"""));
        });
        await pairing.RenameDeviceAsync("phone-7", "Work phone");
        Assert.Single(host.Requests(HttpMethod.Put, phone)).AssertJson("""{"deviceName":"Work phone"}""");
        Assert.Contains(pairing.PairedDevices, device => device.DeviceId == "phone-7" && device.DeviceName == "Work phone");

        host.Route(HttpMethod.Delete, phone, _ =>
        {
            host.Get(Devices, """{"devices":[{"deviceId":"phone-8","deviceName":"Travel phone"}]}""");
            return Task.FromResult(HostBoundary.Json("{}"));
        });
        await pairing.RevokeDeviceAuthorizationAsync("phone-7");
        Assert.Single(host.Requests(HttpMethod.Delete, phone));
        Assert.Equal("phone-8", Assert.Single(pairing.PairedDevices).DeviceId);
    }

    [Fact]
    public async Task DeviceInvalidationAndReconnectReadTheAuthoritativeDeviceList()
    {
        using var host = new HostBoundary();
        host.Get(Devices, PairedPhone);
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var first = await host.ConnectionAsync();
        await first.Reading;
        Assert.Equal("Travel phone", Assert.Single(window.Pairing.PairedDevices).DeviceName);

        host.Get(Devices, """{"devices":[{"deviceId":"phone-7","deviceName":"Work phone"}]}""");
        first.Send("device.updated", "{}");
        await first.AfterFramesAsync();
        Assert.Equal("Work phone", Assert.Single(window.Pairing.PairedDevices).DeviceName);

        host.Get(Devices, """{"devices":[]}""");
        first.Send("device.revoked", "{}");
        await first.AfterFramesAsync();
        Assert.Empty(window.Pairing.PairedDevices);

        host.Get(Devices, """{"devices":[{"deviceId":"tablet-9","deviceName":"Tablet"}]}""");
        first.Disconnect();
        using var resumed = await host.ConnectionAsync();
        await resumed.Reading;
        Assert.Equal("Tablet", Assert.Single(window.Pairing.PairedDevices).DeviceName);
    }

    private static void OfferPairing(HostBoundary host)
    {
        var expiry = DateTimeOffset.UtcNow.AddMinutes(5);
        host.Get(Pairing, $$"""{"requests":[{"pairingId":"request-7","deviceName":"Travel phone","code":"0123","status":"Pending","expiresAt":"{{expiry:O}}"}]}""");
    }
}
