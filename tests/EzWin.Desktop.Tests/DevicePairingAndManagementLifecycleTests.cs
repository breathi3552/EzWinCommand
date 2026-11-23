using EzWin.Desktop.Clients;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

/// <summary>
/// 契约测试集 3：设备与配对管理闭环契约 (DESK-02, PAIR-*, DEV-*)
/// </summary>
public class DevicePairingAndManagementLifecycleTests
{
    [Fact]
    public async Task PassiveCodeGeneratedEvent_DisplaysFourDigitCodeCardAndRemainingCountdown()
    {
        // DESK-02 / PAIR-02, PAIR-03: 被动收到手机发起的 pairing.code_generated，实时展示 4 位验证码、设备名与秒级倒计时，顶栏横幅同步展示
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var mainVm = new MainWindowViewModel(client);
        await mainVm.InitializeAsync();

        // 初始处于 Dashboard 页，无活跃配对
        Assert.Equal(DesktopNavigationPage.Dashboard, mainVm.CurrentPage);
        Assert.False(mainVm.Pairing.HasActivePairing);
        Assert.False(mainVm.IsPairingBannerVisible);

        // SSE 推送 pairing.code_generated
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(300).ToString("o");
        var codeGeneratedJson = $$"""
        {
            "pairingId": "pair-req-1234",
            "code": "8921",
            "deviceName": "小米 14 Pro",
            "expiresAt": "{{expiresAt}}"
        }
        """;

        await mainVm.ProcessSseEventAsync("pairing.code_generated", codeGeneratedJson);

        // Assert 1: DevicePairingViewModel 状态毫秒级建立
        Assert.True(mainVm.Pairing.HasActivePairing);
        Assert.Equal("pair-req-1234", mainVm.Pairing.CurrentPairingId);
        Assert.Equal("8921", mainVm.Pairing.CurrentPairingCode);
        Assert.Equal("小米 14 Pro", mainVm.Pairing.CurrentPairingDeviceName);
        Assert.True(mainVm.Pairing.RemainingSeconds > 250);
        Assert.NotNull(mainVm.Pairing.StatusMessage);
        Assert.Contains("小米 14 Pro", mainVm.Pairing.StatusMessage);

        // Assert 2: 全局顶栏横幅同步提示
        Assert.True(mainVm.IsPairingBannerVisible);
        Assert.Contains("8921", mainVm.PairingBannerText);
        Assert.Contains("小米 14 Pro", mainVm.PairingBannerText);

        // Assert 3: 切换至 Pairing 页面时，顶栏横幅自动收起（避免界面冗余）
        await mainVm.NavigateToAsync(DesktopNavigationPage.Pairing);
        Assert.False(mainVm.IsPairingBannerVisible);

        mainVm.Dispose();
    }

    [Fact]
    public async Task PairingFailedEvent_UpdatesRemainingAttemptsStatus_RetainsActivePairingCodeCard()
    {
        // PAIR-08: 收到 pairing.failed，更新剩余尝试次数提示，且只要未达锁定上限，配对卡片依然保持活跃
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pairingVm = new DevicePairingViewModel(client);
        await pairingVm.InitializeAsync();

        // 建立活跃配对
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(180).ToString("o");
        await pairingVm.HandleEventAsync("pairing.code_generated", $$"""
        {
            "pairingId": "pair-001",
            "code": "5678",
            "deviceName": "iPhone 15",
            "expiresAt": "{{expiresAt}}"
        }
        """);
        Assert.True(pairingVm.HasActivePairing);

        // SSE 推送配对失败（剩余 3 次）
        await pairingVm.HandleEventAsync("pairing.failed", """{ "remainingAttempts": 3, "message": "验证码不正确" }""");

        Assert.True(pairingVm.HasActivePairing);
        Assert.Equal("5678", pairingVm.CurrentPairingCode);
        Assert.NotNull(pairingVm.StatusMessage);
        Assert.Contains("剩余尝试次数：3", pairingVm.StatusMessage);

        pairingVm.Dispose();
    }

    [Fact]
    public async Task TerminalPairingEvents_StateTransitions_ClearsActiveCardAndRefreshesDevices()
    {
        // PAIR-07 ~ PAIR-11: 各种配对终态事件（锁定、超时、取消、成功）驱动状态机收起活跃卡片
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.DevicesResponse = new DeviceListResponse
        {
            Devices = new List<DeviceDto>
            {
                new() { DeviceId = "dev-existing", DeviceName = "已存在设备", CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pairingVm = new DevicePairingViewModel(client);
        await pairingVm.InitializeAsync();

        async Task SetupActivePairingAsync()
        {
            var exp = DateTimeOffset.UtcNow.AddSeconds(100).ToString("o");
            await pairingVm.HandleEventAsync("pairing.code_generated", $$"""{ "pairingId": "p-1", "code": "1122", "expiresAt": "{{exp}}" }""");
            Assert.True(pairingVm.HasActivePairing);
        }

        // 1. pairing.locked (连续 5 次失败锁定 30 秒)
        await SetupActivePairingAsync();
        await pairingVm.HandleEventAsync("pairing.locked", "{}");
        Assert.False(pairingVm.HasActivePairing);
        Assert.Null(pairingVm.CurrentPairingCode);
        Assert.Contains("锁定", pairingVm.StatusMessage);

        // 2. pairing.expired (300 秒超时作废)
        await SetupActivePairingAsync();
        await pairingVm.HandleEventAsync("pairing.expired", "{}");
        Assert.False(pairingVm.HasActivePairing);
        Assert.Null(pairingVm.CurrentPairingCode);
        Assert.Contains("过期", pairingVm.StatusMessage);

        // 3. pairing.cancelled (用户取消)
        await SetupActivePairingAsync();
        await pairingVm.HandleEventAsync("pairing.cancelled", "{}");
        Assert.False(pairingVm.HasActivePairing);
        Assert.Null(pairingVm.CurrentPairingCode);
        Assert.Contains("取消", pairingVm.StatusMessage);

        // 4. pairing.succeeded (配对成功：收起卡片并自动刷新设备列表)
        await SetupActivePairingAsync();
        fakeHandler.DevicesResponse.Devices.Add(new DeviceDto
        {
            DeviceId = "dev-new-phone",
            DeviceName = "新配对手机",
            CreatedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow
        });

        await pairingVm.HandleEventAsync("pairing.succeeded", "{}");
        Assert.False(pairingVm.HasActivePairing);
        Assert.Null(pairingVm.CurrentPairingCode);
        Assert.Contains("成功", pairingVm.StatusMessage);
        Assert.Equal(2, pairingVm.PairedDevices.Count);
        Assert.Contains(pairingVm.PairedDevices, d => d.DeviceId == "dev-new-phone");

        pairingVm.Dispose();
    }

    [Fact]
    public async Task ActiveCancelPairing_DispatchesDeleteRequestAndClearsLocalState()
    {
        // PAIR-10: 桌面端主动取消配对请求
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pairingVm = new DevicePairingViewModel(client);
        await pairingVm.InitializeAsync();

        var exp = DateTimeOffset.UtcNow.AddSeconds(200).ToString("o");
        await pairingVm.HandleEventAsync("pairing.code_generated", $$"""{ "pairingId": "pair-cancel-target", "code": "3344", "expiresAt": "{{exp}}" }""");
        Assert.True(pairingVm.HasActivePairing);

        // Act: 主动取消
        await pairingVm.CancelActivePairingAsync();

        // Assert: 活跃配对卡片立即收起，并发出了取消请求
        Assert.False(pairingVm.HasActivePairing);
        Assert.Null(pairingVm.CurrentPairingCode);
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("pair-cancel-target") && (r.Method == HttpMethod.Delete || r.Method == HttpMethod.Post));

        pairingVm.Dispose();
    }

    [Fact]
    public async Task DeviceManagement_RenameAndRevokeWithSseSync()
    {
        // DEV-01 ~ DEV-04, DEV-10: 设备重命名、吊销及 SSE 实时推送同步
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.DevicesResponse = new DeviceListResponse
        {
            Devices = new List<DeviceDto>
            {
                new() { DeviceId = "dev-101", DeviceName = "安卓平板", CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow },
                new() { DeviceId = "dev-102", DeviceName = "工作笔记本", CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pairingVm = new DevicePairingViewModel(client);
        await pairingVm.InitializeAsync();
        Assert.Equal(2, pairingVm.PairedDevices.Count);

        // Act 1: 重命名设备 dev-101
        await pairingVm.RenameDeviceAsync("dev-101", "我的安卓平板 Pro");
        var dev1 = pairingVm.PairedDevices.First(d => d.DeviceId == "dev-101");
        Assert.Equal("我的安卓平板 Pro", dev1.DeviceName);
        Assert.Contains("我的安卓平板 Pro", pairingVm.StatusMessage);

        // Act 2: 收到 SSE device.updated 事件同步刷新
        var existing = fakeHandler.DevicesResponse.Devices.First(d => d.DeviceId == "dev-102");
        existing.DeviceName = "新版工作笔记本";
        await pairingVm.HandleEventAsync("device.updated", "{}");
        var dev2 = pairingVm.PairedDevices.First(d => d.DeviceId == "dev-102");
        Assert.Equal("新版工作笔记本", dev2.DeviceName);

        // Act 3: 吊销设备 dev-101
        await pairingVm.RevokeDeviceAsync("dev-101");
        Assert.DoesNotContain(pairingVm.PairedDevices, d => d.DeviceId == "dev-101");
        Assert.Single(pairingVm.PairedDevices);
        Assert.Contains("撤销", pairingVm.StatusMessage);

        // Act 4: 远端吊销 dev-102 推送 SSE device.revoked
        fakeHandler.DevicesResponse.Devices.Clear();
        await pairingVm.HandleEventAsync("device.revoked", "{}");
        Assert.Empty(pairingVm.PairedDevices);

        pairingVm.Dispose();
    }
}
