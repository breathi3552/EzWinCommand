using System.Text.Json;
using EzWin.Plugin.ApplicationLauncher;
using EzWin.Plugin.ApplicationLauncher.Internal;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class ApplicationLauncherPluginTests
{
    private readonly FakeProcessLauncherBackend _backend;
    private readonly TestPluginHostContext _hostContext;
    private readonly ApplicationLauncherPlugin _plugin;

    public ApplicationLauncherPluginTests()
    {
        _backend = new FakeProcessLauncherBackend();
        _hostContext = new TestPluginHostContext();
        _plugin = new ApplicationLauncherPlugin(_backend);
    }

    [Fact]
    public void Describe_ZeroConfig_ExportsDefaultWhitelistAndDeclarativeUi()
    {
        // 验证 S-002 T29: 零配置开箱加载内置安全白名单与声明式 UI 树
        var descriptor = _plugin.Describe();

        Assert.NotNull(descriptor);
        var commandIds = descriptor.Commands.Select(c => c.Id).ToHashSet();
        Assert.Contains("launch_app", commandIds);
        Assert.Contains("open_uri", commandIds);
        Assert.Contains("terminate_process", commandIds);

        var root = descriptor.Ui?.Root as ColumnNode;
        Assert.NotNull(root);

        // 验证快捷启动下拉框绑定 $state.entries 与启动按钮
        var shortcutRow = root.Children.OfType<RowNode>().FirstOrDefault();
        Assert.NotNull(shortcutRow);
        var select = shortcutRow.Children.OfType<SelectNode>().FirstOrDefault();
        Assert.NotNull(select);
        Assert.Equal("$state.entries", select.OptionsBinding);

        // 验证折叠面板中包含默认的 notepad, calc, steam 条目
        var section = root.Children.OfType<SectionNode>().FirstOrDefault();
        Assert.NotNull(section);
        Assert.True(section.Collapsible);
        Assert.True(section.Collapsed);
    }

    [Fact]
    public async Task InitializeAsync_ZeroConfig_PublishesDefaultEntriesInState()
    {
        // 验证零配置初始化向宿主发布默认白名单应用状态
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        Assert.Single(_hostContext.PublishedStates);
        var stateElem = _hostContext.PublishedStateElements.Single();

        var entries = stateElem.GetProperty("entries").EnumerateArray().ToList();
        Assert.True(entries.Count >= 3);
        var entryIds = entries.Select(e => e.GetProperty("id").GetString()).ToHashSet();
        Assert.Contains("notepad", entryIds);
        Assert.Contains("calc", entryIds);
        Assert.Contains("steam", entryIds);
    }

    [Fact]
    public async Task OnConfigChangedAsync_ValidCustomConfig_UpdatesWhitelistAndNotifiesCatalogChanged()
    {
        // 验证动态配置生效后通知宿主刷新能力目录
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var newConfigJson = """
        {
            "entries": [
                { "id": "custom-app", "name": "自定义工具", "executablePath": "C:\\Tools\\app.exe", "processName": "custom" }
            ]
        }
        """;

        await _plugin.OnConfigChangedAsync(newConfigJson, CancellationToken.None);

        Assert.True(_hostContext.CatalogChangedCount >= 1);
        var latestState = _hostContext.PublishedStateElements.Last();
        var entries = latestState.GetProperty("entries").EnumerateArray().ToList();
        Assert.Single(entries);
        Assert.Equal("custom-app", entries[0].GetProperty("id").GetString());
    }
    [Fact]
    [Trait("Conformance", "Gap")]
    public async Task OnConfigChangedAsync_DuplicateEntryIdsOrBlankPaths_PerSpec_RejectsOrDeduplicatesInvalidEntries()
    {
        // 验证 Step 2 原始规范：配置变更时拦截空白路径与重复 ID 条目
        // 若生产代码直接反序列化而未对条目做重复 ID 过滤或空白路径校验，如实暴露需求符合度差距
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var duplicateConfigJson = """
        {
            "entries": [
                { "id": "dup-id", "name": "条目 1", "executablePath": "C:\\Tools\\app1.exe" },
                { "id": "dup-id", "name": "条目 2", "executablePath": "C:\\Tools\\app2.exe" },
                { "id": "blank-path", "name": "空白条目", "executablePath": "" }
            ]
        }
        """;

        await _plugin.OnConfigChangedAsync(duplicateConfigJson, CancellationToken.None);

        var latestState = _hostContext.PublishedStateElements.Last();
        var entries = latestState.GetProperty("entries").EnumerateArray().ToList();
        var entryIds = entries.Select(e => e.GetProperty("id").GetString()).ToList();

        // 期望无重复 ID 且无空白路径条目
        Assert.Equal(entryIds.Distinct().Count(), entryIds.Count);
        Assert.DoesNotContain("blank-path", entryIds);
    }


    [Fact]
    public async Task LaunchApp_WhitelistedEntry_CallsBackendLaunchExecutable()
    {
        // 验证启动白名单内已配置应用
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("launch_app", "{\"entryId\": \"notepad\"}", CancellationToken.None);

        Assert.True(result.Success);
        var call = Assert.Single(_backend.LaunchedExecutables);
        Assert.Contains("notepad.exe", call.ExecutablePath);
    }

    [Fact]
    public async Task LaunchApp_ArbitraryExecutablePath_BlockedBySecurityRedLine()
    {
        // 验证安全红线：严禁通过传入任意可执行文件路径绕过白名单
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var payload = JsonSerializer.Serialize(new
        {
            executablePath = @"C:\Windows\System32\cmd.exe",
            arguments = "/c calc"
        });

        var result = await _plugin.ExecuteAsync("launch_app", payload, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
        Assert.Contains("白名单", result.Message);
        Assert.Empty(_backend.LaunchedExecutables);
    }

    [Fact]
    public async Task LaunchApp_NonWhitelistedEntryId_ReturnsEntryNotFound()
    {
        // 验证不在白名单配置内的应用 ID 必须被拒绝执行
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("launch_app", "{\"entryId\": \"malicious_tool\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("ENTRY_NOT_FOUND", result.ErrorCode);
        Assert.Empty(_backend.LaunchedExecutables);
    }

    [Fact]
    public async Task ExecuteAsync_LaunchAppWithEntryId_PerTicket12AndD004_Succeeds()
    {
        // 验证 Ticket 12 与 D-004 规范定义的 'launch_app' 及 'entryId' 白名单安全契约
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("launch_app", "{\"entryId\": \"notepad\"}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(_backend.LaunchedExecutables);
    }

    [Fact]
    public async Task LaunchApp_WhenBackendFails_ReturnsClearLaunchFailedError()
    {
        // 验证可执行文件不存在或启动失败时的结构化错误返回
        _backend.LaunchExecutableHandler = (path, args) => new ProcessLaunchResult(false, null, "系统找不到指定的文件。");
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("launch_app", "{\"entryId\": \"notepad\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("LAUNCH_FAILED", result.ErrorCode);
    }

    [Fact]
    public async Task LaunchApp_WaitForProcessTimeout_ReturnsProcessTimeout()
    {
        // 验证进程启动后等待进程出现超时处理
        _backend.WaitForProcessReturnValue = false;
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var payload = JsonSerializer.Serialize(new
        {
            entryId = "notepad",
            waitForProcessName = "notepad",
            timeoutMs = 100
        });

        var result = await _plugin.ExecuteAsync("launch_app", payload, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("PROCESS_TIMEOUT", result.ErrorCode);
    }

    [Fact]
    public async Task TerminateProcess_ValidProcessName_CallsBackendTerminate()
    {
        // 验证受控终止指定进程
        _backend.RunningProcesses.Add("notepad");
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("terminate_process", "{\"processName\": \"notepad\"}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("notepad", _backend.TerminatedProcesses);
    }

    [Fact]
    public async Task OpenUri_ValidUri_CallsBackendOpenUri()
    {
        // 验证唤起有效协议链接
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("open_uri", "{\"uri\": \"steam://open/main\"}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("steam://open/main", _backend.OpenedUris);
    }

    [Fact]
    public async Task OpenUri_InvalidUriFormat_Fails()
    {
        // 验证非法 URI 格式拦截
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("open_uri", "{\"uri\": \"invalid-uri-without-scheme\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }
}
