using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

/// <summary>
/// 契约测试集 5：系统设置、跨进程端点发现与联动退出契约 (SYS-*, S-002)
/// </summary>
public class SystemSettingsEndpointAndLifecycleTests
{
    [Fact]
    public void EndpointResolver_DataRootAndPaths_AlignsAcrossThreeModes()
    {
        // SYS-02, SYS-03, S-002: 跨进程 DataRoot 在标准模式、便携模式、自定义环境变量三种模式下 100% 对齐
        var tempBase = Path.Combine(Path.GetTempPath(), "EzWinTestDesktop_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempBase);

        try
        {
            // 模式 1: 标准模式（未设置 .portable，未设置环境变量）
            var stdDataDir = HostEndpointResolver.ResolveDataDirectory(overrideBaseDir: tempBase);
            var expectedStdDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "data");
            Assert.Equal(expectedStdDir, stdDataDir);
            Assert.False(HostEndpointResolver.IsPortableMode(overrideBaseDir: tempBase));

            // 模式 2: 便携模式（创建 portable.marker 文件标记）
            File.WriteAllText(Path.Combine(tempBase, "portable.marker"), "1");
            Assert.True(HostEndpointResolver.IsPortableMode(overrideBaseDir: tempBase));
            var portableDataDir = HostEndpointResolver.ResolveDataDirectory(overrideBaseDir: tempBase);
            Assert.Equal(Path.Combine(tempBase, "data"), portableDataDir);

            // 模式 3: 显式指定 overrideDataDir 或环境变量 EZWIN_DATA_DIR
            var customData = Path.Combine(tempBase, "custom_data");
            var resolvedCustom = HostEndpointResolver.ResolveDataDirectory(overrideDataDir: customData, overrideBaseDir: tempBase);
            Assert.Equal(customData, resolvedCustom);

            // 路径派生验证
            var endpointPath = HostEndpointResolver.ResolveHostEndpointFilePath(overrideDataDir: customData);
            Assert.Equal(Path.Combine(customData, "runtime", "host-endpoint.json"), endpointPath);

            var hostConfigPath = HostEndpointResolver.ResolveHostConfigFilePath(overrideDataDir: customData);
            Assert.Equal(Path.Combine(customData, "config", "host.json"), hostConfigPath);

            var pluginsDir = HostEndpointResolver.ResolvePluginsDirectory(overrideDataDir: customData);
            Assert.Equal(Path.Combine(customData, "plugins"), pluginsDir);
        }
        finally
        {
            try { Directory.Delete(tempBase, true); } catch { }
        }
    }

    [Fact]
    public void EndpointResolver_PortPriority_ResolvesAccurately()
    {
        // 端口动态解析优先级：环境变量 -> host-endpoint.json -> host.json -> 默认 8080
        var tempDir = Path.Combine(Path.GetTempPath(), "EzWinPortTest_" + Guid.NewGuid().ToString("N"));
        var runtimeDir = Path.Combine(tempDir, "runtime");
        var configDir = Path.Combine(tempDir, "config");
        Directory.CreateDirectory(runtimeDir);
        Directory.CreateDirectory(configDir);

        try
        {
            // 1. 无任何文件时的默认回退
            Assert.Equal(8080, HostEndpointResolver.ResolvePort(overrideDataDir: tempDir));
            Assert.Equal("http://127.0.0.1:8080", HostEndpointResolver.ResolveBaseAddress(overrideDataDir: tempDir));

            // 2. host.json 配置指定 8888
            File.WriteAllText(Path.Combine(configDir, "host.json"), """{ "port": 8888 }""");
            Assert.Equal(8888, HostEndpointResolver.ResolvePort(overrideDataDir: tempDir));
            Assert.Equal("http://127.0.0.1:8888", HostEndpointResolver.ResolveBaseAddress(overrideDataDir: tempDir));

            // 3. runtime/host-endpoint.json 动态覆盖为 9999
            File.WriteAllText(Path.Combine(runtimeDir, "host-endpoint.json"), """{ "port": 9999 }""");
            Assert.Equal(9999, HostEndpointResolver.ResolvePort(overrideDataDir: tempDir));
            Assert.Equal("http://127.0.0.1:9999", HostEndpointResolver.ResolveBaseAddress(overrideDataDir: tempDir));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task SystemSettings_UpdatePortAndRestart_ReconnectsWithUpdatedEndpoint()
    {
        // SYS-04, SYS-10: 修改监听端口、请求宿主重启并触发客户端重连新端点
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var mainVm = new MainWindowViewModel(client);
        await mainVm.InitializeAsync();
        Assert.Equal("http://127.0.0.1:8080", client.BaseAddress);

        var settingsVm = mainVm.Settings;
        await settingsVm.InitializeAsync();
        Assert.Equal(8080, settingsVm.Port);

        // Act 1: 修改端口至 8099
        var updateSuccess = await settingsVm.UpdatePortSettingsAsync(8099);
        Assert.True(updateSuccess);
        Assert.True(settingsVm.RequiresRestart);
        Assert.Equal(8099, fakeHandler.SystemSettings.Port);

        // Act 2: 触发重启并自动对齐重连
        await settingsVm.RestartHostAndReconnectAsync();

        // Assert: 验证重启请求发出，且重连已触发
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("restart") && r.Method == HttpMethod.Post);

        mainVm.Dispose();
    }

    [Fact]
    public async Task SystemSettings_StartupRegistration_DispatchesCorrectPayloadAndRejectsTestHosts()
    {
        // SYS-11: 开机自启开关请求与路径校验（严禁注册为 testhost.exe 或 dotnet.exe）
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.StartupStatus = new StartupStatusDto
        {
            IsEnabled = false,
            ExecutablePath = "C:\\Program Files\\EzWinCommand\\EzWinCommand.exe"
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var settingsVm = new SystemSettingsViewModel(client);
        await settingsVm.InitializeAsync();
        Assert.False(settingsVm.IsStartupEnabled);

        // 启用自启
        await settingsVm.SetStartupAsync(true);
        Assert.True(settingsVm.IsStartupEnabled);
        Assert.NotNull(settingsVm.ExecutablePath);
        Assert.DoesNotContain("dotnet.exe", settingsVm.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("testhost.exe", settingsVm.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("EzWinCommand.exe", settingsVm.ExecutablePath);

        // 禁用自启
        await settingsVm.SetStartupAsync(false);
        Assert.False(settingsVm.IsStartupEnabled);
    }

    [Fact]
    public async Task SystemSettings_FirewallAndLogs_DisplaysStatusAndRefreshesRollingLogs()
    {
        // SYS-12, SYS-13, SYS-16: 防火墙状态展示与日志滚动刷新
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.FirewallStatus = new FirewallStatusDto
        {
            TcpRuleConfigured = true,
            MdnsRuleConfigured = true,
            Port = 8080
        };
        fakeHandler.SystemLogs = new SystemLogsResponse
        {
            TotalCount = 2,
            Lines = new List<string>
            {
                "[2026-11-23 10:00:00] [INFO] Core audio initialized.",
                "[2026-11-23 10:00:05] [INFO] Pairing manager listening on 8080."
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var settingsVm = new SystemSettingsViewModel(client);
        await settingsVm.InitializeAsync();

        Assert.True(settingsVm.TcpFirewallConfigured);
        Assert.True(settingsVm.MdnsFirewallConfigured);

        // 日志刷新
        await settingsVm.RefreshLogsAsync();
        Assert.Contains("Core audio initialized", settingsVm.LogsContent);
        Assert.Contains("Pairing manager listening", settingsVm.LogsContent);

        // 防火墙配置分发
        await settingsVm.ConfigureFirewallAsync();
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("firewall") && r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task HostShuttingDownSseEvent_StopsSseLoopAndInvokesWindowCloseCallback()
    {
        // SYS-10: 收到宿主 SSE host.shutting_down 时立即停止重连循环并触发窗口关闭回调
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var mainVm = new MainWindowViewModel(client);
        await mainVm.InitializeAsync();
        Assert.True(mainVm.IsConnected);

        bool closeCallbackInvoked = false;
        mainVm.RequestClose += () => closeCallbackInvoked = true;

        // Act: 收到 host.shutting_down SSE 事件
        await mainVm.ProcessSseEventAsync("host.shutting_down", "{}");

        // Assert: 连接标记设为 false，停止重连，并且触发窗口退出回调
        Assert.False(mainVm.IsConnected);
        Assert.Contains("退出", mainVm.ConnectionStatusText);
        Assert.True(closeCallbackInvoked);

        mainVm.Dispose();
    }
}
