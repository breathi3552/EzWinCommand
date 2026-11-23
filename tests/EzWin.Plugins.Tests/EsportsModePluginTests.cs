using System.Text.Json;
using EzWin.Plugin.EsportsMode;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class EsportsModePluginTests
{
    private readonly FakeEsportsModeBackend _backend;
    private readonly TestPluginHostContext _hostContext;
    private readonly EsportsModePlugin _plugin;

    public EsportsModePluginTests()
    {
        _backend = new FakeEsportsModeBackend();
        _hostContext = new TestPluginHostContext(initialConfigJson: """
        {
            "yyRoomId": "87362133",
            "yyPath": "C:\\Program Files\\YY\\YY.exe",
            "steamPath": "C:\\Program Files (x86)\\Steam\\steam.exe",
            "steamEntryId": "steam",
            "enterAudioDevice": "耳机 (USB Audio)",
            "exitAudioDevice": "扬声器 (Realtek Audio)"
        }
        """);

        _plugin = new EsportsModePlugin(_backend);
    }

    [Fact]
    public void Describe_ExportsDeclarativeUiAndCommands()
    {
        // 验证 Describe() 导出的进/退电竞按钮与折叠配置面板
        var descriptor = _plugin.Describe();

        Assert.NotNull(descriptor);
        var commandIds = descriptor.Commands.Select(c => c.Id).ToHashSet();
        Assert.Contains("enter_esports", commandIds);
        Assert.Contains("exit_esports", commandIds);
        Assert.Contains("update_settings", commandIds);
        Assert.Contains("refresh_devices", commandIds);

        var root = descriptor.Ui?.Root as ColumnNode;
        Assert.NotNull(root);

        // 验证顶部操作行包含进入与退出电竞按钮
        var actionRow = root.Children.OfType<RowNode>().FirstOrDefault();
        Assert.NotNull(actionRow);
        Assert.Contains(actionRow.Children.OfType<ButtonNode>(), b => b.Command == "enter_esports");
        Assert.Contains(actionRow.Children.OfType<ButtonNode>(), b => b.Command == "exit_esports");

        // 验证折叠配置面板
        var section = root.Children.OfType<SectionNode>().FirstOrDefault();
        Assert.NotNull(section);
        Assert.True(section.Collapsible);
    }

    [Fact]
    public async Task UpdateSettings_ValidNumericYyRoomId_SavesConfigAndNotifiesCatalog()
    {
        // 验证 GAME-02: YY 房间号有效纯数字时允许保存配置
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var payload = JsonSerializer.Serialize(new
        {
            yyRoomId = "998877"
        });

        var result = await _plugin.ExecuteAsync("update_settings", payload, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(_hostContext.SavedConfig);
        Assert.Equal("998877", _hostContext.SavedConfig.Value.GetProperty("yyRoomId").GetString());
        Assert.True(_hostContext.CatalogChangedCount >= 1);
    }

    [Fact]
    public async Task UpdateSettings_NonNumericYyRoomId_ReturnsValidationError()
    {
        // 验证 GAME-02: YY 房间号必须为纯数字，非数字字符串直接拦截
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var payload = JsonSerializer.Serialize(new
        {
            yyRoomId = "invalid_room_abc"
        });

        var result = await _plugin.ExecuteAsync("update_settings", payload, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task EnterEsports_CompleteWorkflow_ExecutesStepsInStrictOrder()
    {
        // 验证 GAME-01 ~ GAME-09, PLUG-ESPORTS-01: 按严格次序执行切音频 -> 唤起 YY -> 启动游戏
        var executionLog = new List<string>();

        _hostContext.CommandInvoker = (targetPlugin, cmd, args) =>
        {
            executionLog.Add($"{targetPlugin}.{cmd}");
            return Task.FromResult(CommandResult.Ok());
        };

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.True(result.Success);

        // 验证严格顺序
        Assert.Equal(3, executionLog.Count);
        Assert.Equal("ezwin.audio-device.set_default_output", executionLog[0]);
        Assert.Equal("ezwin.application-launcher.open_uri", executionLog[1]);
        Assert.Equal("ezwin.application-launcher.launch_app", executionLog[2]);

        // 验证音频切换参数覆盖 Console / Multimedia / Communications (roleScope = all)
        var audioCall = _hostContext.InvokedCommands.First(c => c.TargetPluginId == "ezwin.audio-device");
        using var audioDoc = JsonDocument.Parse(audioCall.ArgsJson!);
        Assert.Equal("all", audioDoc.RootElement.GetProperty("roleScope").GetString());

        // 验证 YY URI 携带纯数字房间号
        var yyCall = _hostContext.InvokedCommands.First(c => c.CommandId == "open_uri");
        using var yyDoc = JsonDocument.Parse(yyCall.ArgsJson!);
        var uri = yyDoc.RootElement.GetProperty("uri").GetString();
        Assert.Contains("yy://join:room_id=87362133", uri);

        // 验证状态切为 running
        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal("running", latestState.GetProperty("status").GetString());
    }

    [Fact]
    public async Task EnterEsports_WhenAudioSwitchFails_FastFailsAndDoesNotLaunchYYOrGame()
    {
        // 验证 GAME-10: 首错停止原则。第 1 步切音频失败立即中止，绝对不调用第 2、3 步
        _hostContext.CommandInvoker = (targetPlugin, cmd, args) =>
        {
            if (targetPlugin == "ezwin.audio-device")
            {
                return Task.FromResult(CommandResult.Fail("声卡设备未插好", "DEVICE_NOT_FOUND"));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("AUDIO_SWITCH_FAILED", result.ErrorCode);

        // 验证后续命令未被调用
        Assert.Single(_hostContext.InvokedCommands);
        Assert.DoesNotContain(_hostContext.InvokedCommands, c => c.CommandId == "open_uri");
        Assert.DoesNotContain(_hostContext.InvokedCommands, c => c.CommandId == "launch_app");

        // 验证状态机记录失败阶段并标记为 error
        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal("error", latestState.GetProperty("status").GetString());
        Assert.Equal("switch_audio", latestState.GetProperty("failedStage").GetString());
    }

    [Fact]
    public async Task EnterEsports_WhenYyLaunchFails_FastFailsAndDoesNotLaunchGame()
    {
        // 验证 GAME-10: 第 2 步 YY 失败立即中止，绝对不调用第 3 步启动游戏
        _hostContext.CommandInvoker = (targetPlugin, cmd, args) =>
        {
            if (cmd == "open_uri")
            {
                return Task.FromResult(CommandResult.Fail("YY 协议未注册", "URI_NOT_FOUND"));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("YY_LAUNCH_FAILED", result.ErrorCode);

        // 验证未调用启动游戏
        Assert.DoesNotContain(_hostContext.InvokedCommands, c => c.CommandId == "launch_app");

        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal("error", latestState.GetProperty("status").GetString());
        Assert.Equal("launch_yy", latestState.GetProperty("failedStage").GetString());
    }

    [Fact]
    public async Task ExitEsports_TerminatesGameAndYY_PreservesSteam_AndRestoresAudio()
    {
        // 验证 GAME-11 ~ GAME-14, PLUG-ESPORTS-02: 退出电竞模式关闭 cs2 与 YY、切回目标音频，且严格保留 Steam 不被关闭
        var terminatedProcesses = new List<string>();

        _hostContext.CommandInvoker = (targetPlugin, cmd, args) =>
        {
            if (cmd == "terminate_process" && args != null)
            {
                using var doc = JsonDocument.Parse(args);
                terminatedProcesses.Add(doc.RootElement.GetProperty("processName").GetString()!);
                return Task.FromResult(CommandResult.Ok(new { terminatedCount = 1 }));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("exit_esports", null, CancellationToken.None);

        Assert.True(result.Success);

        // 验证关闭了 cs2 与 YY
        Assert.Contains("cs2", terminatedProcesses);
        Assert.Contains("YY", terminatedProcesses);

        // 验证严格保留 Steam (GAME-13)
        Assert.DoesNotContain("steam", terminatedProcesses, StringComparer.OrdinalIgnoreCase);

        // 验证调用了切回音箱音频
        var audioCalls = _hostContext.InvokedCommands.Where(c => c.TargetPluginId == "ezwin.audio-device").ToList();
        Assert.NotEmpty(audioCalls);
        var lastAudio = audioCalls.Last();
        Assert.Contains("扬声器 (Realtek Audio)", lastAudio.ArgsJson);

        // 验证状态机恢复 idle
        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal("idle", latestState.GetProperty("status").GetString());
    }

    [Fact]
    [Trait("Conformance", "Gap")]
    public async Task ExitEsports_WhenExitAudioNotConfigured_RestoresOriginalPreEntryDevice()
    {
        // 验证 Step 2 规范需求：若未配置显式 exitAudioDevice，退出电竞模式应自动恢复进入前记录的原始音频设备
        // 若生产代码仅检查 ExitAudioDevice 是否非空而未记录/恢复现场原始音频，如实暴露需求符合度差距
        var noExitConfigContext = new TestPluginHostContext(initialConfigJson: """
        {
            "yyRoomId": "87362133",
            "steamEntryId": "steam",
            "enterAudioDevice": "耳机 (USB Audio)",
            "exitAudioDevice": null
        }
        """);

        // 设置音频设备插件的当前默认设备快照
        var originalDeviceJson = """
        {
            "defaultOutputId": "original-speaker-id",
            "outputDevices": [
                { "id": "original-speaker-id", "name": "原厂音箱", "isDefault": true }
            ]
        }
        """;
        using var originalDoc = JsonDocument.Parse(originalDeviceJson);
        noExitConfigContext.SetPeerPluginState("ezwin.audio-device", originalDoc.RootElement);

        var plugin = new EsportsModePlugin(_backend);
        await plugin.InitializeAsync(noExitConfigContext, CancellationToken.None);

        // 进入电竞模式
        await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        // 退出电竞模式
        await plugin.ExecuteAsync("exit_esports", null, CancellationToken.None);

        // 验证是否尝试切回原厂音箱
        var audioRestoreCall = noExitConfigContext.InvokedCommands
            .Where(c => c.TargetPluginId == "ezwin.audio-device" && c.ArgsJson != null && c.ArgsJson.Contains("original-speaker-id"))
            .FirstOrDefault();

        Assert.NotNull(audioRestoreCall.ArgsJson);
    }

    [Fact]
    public async Task AudioDeviceSync_UpdatesOutputOptions_WhenPeerStateChanges()
    {
        // 验证跨插件联动：音频设备插件推送新设备时，EsportsMode 动态更新音频设备下拉框
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var peerStateJson = """
        {
            "outputDevices": [
                { "id": "dev-1", "name": "新插耳机", "isDefault": true },
                { "id": "dev-2", "name": "新插音箱", "isDefault": false }
            ]
        }
        """;

        using var doc = JsonDocument.Parse(peerStateJson);
        _hostContext.SetPeerPluginState("ezwin.audio-device", doc.RootElement);

        var latestState = _hostContext.PublishedStateElements.Last();
        var devices = latestState.GetProperty("audioOutputDevices").EnumerateArray().ToList();
        var deviceNames = devices.Select(d => d.GetProperty("value").GetString()).ToHashSet();

        Assert.Contains("新插耳机", deviceNames);
        Assert.Contains("新插音箱", deviceNames);
    }
}
