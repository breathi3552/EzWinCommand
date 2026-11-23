using EzWin.Plugin.OledScreenSaver;
using EzWin.Plugin.OledScreenSaver.Internal;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class OledScreenSaverPluginTests
{
    private readonly FakeOledScreenSaverBackend _backend;
    private readonly FakeOledTicker _ticker;
    private readonly TestPluginHostContext _hostContext;
    private readonly OledScreenSaverPlugin _plugin;

    public OledScreenSaverPluginTests()
    {
        _backend = new FakeOledScreenSaverBackend();
        _ticker = new FakeOledTicker();
        _hostContext = new TestPluginHostContext();
        _plugin = new OledScreenSaverPlugin(_backend, () => _ticker);
    }

    [Fact]
    public void Describe_ExportsDeclarativeUiAndCommands()
    {
        // 验证 Describe() 导出的 UI 树与命令描述符
        var descriptor = _plugin.Describe();

        Assert.NotNull(descriptor);
        var commandIds = descriptor.Commands.Select(c => c.Id).ToHashSet();
        Assert.Contains("start_protection", commandIds);

        var root = descriptor.Ui?.Root as ColumnNode;
        Assert.NotNull(root);

        // 验证状态文本胶囊与进度条
        var firstRow = root.Children.OfType<RowNode>().FirstOrDefault();
        Assert.NotNull(firstRow);
        Assert.Contains(firstRow.Children.OfType<TextNode>(), t => t.Value == "$state.statusText" && t.Variant == "badge");

        var progressNode = root.Children.OfType<ProgressNode>().FirstOrDefault();
        Assert.NotNull(progressNode);
        Assert.Equal("$state.progressPercent", progressNode.Value);
        Assert.Equal(100.0, progressNode.Max);

        var secondRow = root.Children.OfType<RowNode>().Skip(1).FirstOrDefault();
        Assert.NotNull(secondRow);
        Assert.Contains(secondRow.Children.OfType<ButtonNode>(), b => b.Command == "start_protection");
    }

    [Fact]
    public async Task InitializeAsync_PublishesInitialIdleState()
    {
        // 验证初始化时处于 Idle 状态且未启用
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        Assert.Single(_hostContext.PublishedStates);
        var stateElem = _hostContext.PublishedStateElements.Single();

        Assert.Equal(OledPhase.Idle, stateElem.GetProperty("phase").GetString());
        Assert.Equal(0, stateElem.GetProperty("remainingSeconds").GetInt32());
        Assert.Equal("未启用", stateElem.GetProperty("statusText").GetString());
        Assert.Equal(0.0, stateElem.GetProperty("progressPercent").GetDouble());
    }

    [Fact]
    public async Task StartProtection_ReturnsImmediately_AndStartsInitialCountdown()
    {
        // 验证 OLED-01, OLED-02, OLED-03, PLUG-OLED-01: 启动护屏非阻塞返回，开启 5 秒倒计时浮窗与系统监听
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(_backend.IsMonitoring);
        Assert.True(_backend.IsCountdownWindowVisible);
        Assert.Equal(5, _backend.CountdownWindowSeconds);
        Assert.True(_ticker.IsRunning);

        var stateElem = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.InitialCountdown, stateElem.GetProperty("phase").GetString());
        Assert.Equal(5, stateElem.GetProperty("remainingSeconds").GetInt32());
        Assert.Equal(5, stateElem.GetProperty("totalSeconds").GetInt32());
        Assert.Equal(100.0, stateElem.GetProperty("progressPercent").GetDouble());
    }

    [Fact]
    public async Task ExecuteAsync_StartProtectionCommand_PerTicket07AndD004_Succeeds()
    {
        // 验证 Ticket 07 与 D-004 规范定义的 'start_protection' 命令契约
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task CountdownTicks_UpdatesWindowAndPublishesProgress_UntilDisplayTurnedOff()
    {
        // 验证 OLED-02, OLED-04: 每秒推进剩余秒数与进度，倒计时结束触发 SC_MONITORPOWER 关屏
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        // Tick 1 (4s left)
        _ticker.Tick();
        Assert.Equal(4, _backend.LastUpdatedCountdownSeconds);
        var state1 = _hostContext.PublishedStateElements.Last();
        Assert.Equal(4, state1.GetProperty("remainingSeconds").GetInt32());
        Assert.Equal(80.0, state1.GetProperty("progressPercent").GetDouble());

        // Tick 2 (3s left)
        _ticker.Tick();
        Assert.Equal(3, _backend.LastUpdatedCountdownSeconds);
        var state2 = _hostContext.PublishedStateElements.Last();
        Assert.Equal(3, state2.GetProperty("remainingSeconds").GetInt32());
        Assert.Equal(60.0, state2.GetProperty("progressPercent").GetDouble());

        // Tick 3 (2s left)
        _ticker.Tick();
        // Tick 4 (1s left)
        _ticker.Tick();
        // Tick 5 (0s left -> 关屏)
        _ticker.Tick();

        Assert.Single(_backend.TurnOffDisplayCalls);
        Assert.False(_backend.IsCountdownWindowVisible);

        var finalState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.ScreenOff, finalState.GetProperty("phase").GetString());
        Assert.Equal(0, finalState.GetProperty("remainingSeconds").GetInt32());
        Assert.Contains("已关闭", finalState.GetProperty("statusText").GetString());
    }

    [Fact]
    public async Task DisplayPowerOn_Starts60SecondReProtectionCountdown()
    {
        // 验证 OLED-05, OLED-06, OLED-07, PLUG-OLED-02: 屏幕亮起开启 60 秒再保护倒计时循环
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        // 推进 5 秒关屏
        for (int i = 0; i < 5; i++) _ticker.Tick();
        Assert.Single(_backend.TurnOffDisplayCalls);

        // 模拟显示器电源亮起通知 (GUID_MONITOR_POWER_ON)
        Assert.NotNull(_backend.OnDisplayPowerOn);
        _backend.OnDisplayPowerOn();

        var wakeState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.WakeCountdown, wakeState.GetProperty("phase").GetString());
        Assert.Equal(60, wakeState.GetProperty("remainingSeconds").GetInt32());
        Assert.Equal(60, wakeState.GetProperty("totalSeconds").GetInt32());
        Assert.Contains("60", wakeState.GetProperty("statusText").GetString());

        // 推进 60 秒后再次关屏
        for (int i = 0; i < 60; i++) _ticker.Tick();

        Assert.Equal(2, _backend.TurnOffDisplayCalls.Count);
        var offState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.ScreenOff, offState.GetProperty("phase").GetString());
    }

    [Fact]
    public async Task KeyDown_CancelsScreenSaverImmediately_AndCleansUp()
    {
        // 验证 OLED-08, OLED-09, RISK-04: 任意键盘按键彻底终止护屏并释放所有资源
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        Assert.NotNull(_backend.OnKeyDown);
        _backend.OnKeyDown();

        Assert.False(_ticker.IsRunning);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsCountdownWindowVisible);

        var state = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.Idle, state.GetProperty("phase").GetString());
        Assert.Equal("未启用", state.GetProperty("statusText").GetString());
        Assert.Equal(0, state.GetProperty("remainingSeconds").GetInt32());
    }
    [Fact]
    public async Task MouseActions_DoNotTriggerCancellation_PerRisk04()
    {
        // 验证 OLED-10, RISK-04: 鼠标移动与普通点击绝不能退出护屏
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        // 推进 5 秒关屏
        for (int i = 0; i < 5; i++) _ticker.Tick();
        var offState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.ScreenOff, offState.GetProperty("phase").GetString());

        // 鼠标晃动亮屏（底层收到显示器亮屏通知，进入 60 秒再保护循环）
        _backend.OnDisplayPowerOn?.Invoke();
        var wakeState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.WakeCountdown, wakeState.GetProperty("phase").GetString());

        // 验证状态机仍在运行中，未被鼠标取消退出至 Idle
        Assert.True(_ticker.IsRunning);
        Assert.True(_backend.IsMonitoring);
    }


    [Fact]
    public async Task WindowCancelButton_CancelsScreenSaverImmediately()
    {
        // 验证 OLED-11: 倒计时窗口上的取消按钮结束流程
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        Assert.NotNull(_backend.OnCancelCountdown);
        _backend.OnCancelCountdown();

        Assert.False(_ticker.IsRunning);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsCountdownWindowVisible);

        var state = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.Idle, state.GetProperty("phase").GetString());
    }

    [Fact]
    public async Task Reentry_InvalidatesPreviousCountdown_AndRestartsCleanly()
    {
        // 验证 OLED-13, OLED-14: 重复进入时通过代际 Token 废弃旧倒计时，防止旧计时器误关屏
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        // 前进 2 秒
        _ticker.Tick();
        _ticker.Tick();
        Assert.Equal(3, _backend.LastUpdatedCountdownSeconds);

        // 重复触发启动命令
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        // 重新从 5 秒开始
        var state = _hostContext.PublishedStateElements.Last();
        Assert.Equal(5, state.GetProperty("remainingSeconds").GetInt32());
        Assert.Empty(_backend.TurnOffDisplayCalls);
    }

    [Fact]
    public async Task StopAsync_CancelsScreenSaver_AndDisposesAllResources()
    {
        // 验证 OLED-16: 插件停止时彻底清理窗口、计时器与监听器，绝不锁死屏幕
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.ExecuteAsync("start_protection", null, CancellationToken.None);

        await _plugin.StopAsync(CancellationToken.None);

        Assert.False(_ticker.IsRunning);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsCountdownWindowVisible);

        var state = _hostContext.PublishedStateElements.Last();
        Assert.Equal(OledPhase.Idle, state.GetProperty("phase").GetString());
    }
}
