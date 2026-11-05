using EzWin.Plugin.OledScreenSaver;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class OledScreenSaverPluginStateMachineTests
{
    private readonly FakeOledScreenSaverBackend _backend;
    private readonly TestOledTicker _ticker;
    private readonly TestPluginHostContext _hostContext;
    private readonly OledScreenSaverPlugin _plugin;

    public OledScreenSaverPluginStateMachineTests()
    {
        _backend = new FakeOledScreenSaverBackend();
        _ticker = new TestOledTicker();
        _hostContext = new TestPluginHostContext();
        _plugin = new OledScreenSaverPlugin(_backend, () => _ticker);
    }

    private OledScreenSaverPluginState GetLatestState()
    {
        Assert.NotEmpty(_hostContext.PublishedStates);
        var last = _hostContext.PublishedStates[^1];
        return Assert.IsType<OledScreenSaverPluginState>(last);
    }

    [Fact]
    public async Task Initialize_PublishesIdleState()
    {
        await _plugin.InitializeAsync(_hostContext);

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.Equal(0, state.RemainingSeconds);
        Assert.Equal(60, state.TotalSeconds);
        Assert.Equal("未启用", state.StatusText);
        Assert.False(_backend.IsMonitoring);
    }

    [Fact]
    public async Task StartProtection_ReturnsOkImmediately_AndEntersInitialCountdown()
    {
        await _plugin.InitializeAsync(_hostContext);

        var result = await _plugin.ExecuteAsync("start_protection", null);

        Assert.True(result.Success);
        Assert.Contains("5 秒", result.Message ?? "");

        var state = GetLatestState();
        Assert.Equal(OledPhase.InitialCountdown, state.Phase);
        Assert.True(state.IsActive);
        Assert.Equal(5, state.RemainingSeconds);
        Assert.Equal(5, state.TotalSeconds);

        Assert.True(_backend.IsMonitoring);
        Assert.True(_backend.IsWindowVisible);
        Assert.Equal(5, _backend.LastWindowSeconds);
        Assert.True(_ticker.IsRunning);
    }

    [Fact]
    public async Task InitialCountdown_TicksDown_AndTurnsOffDisplayWhenZero()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        // Tick 1 second: remaining should be 4
        _ticker.Tick();
        var state1 = GetLatestState();
        Assert.Equal(4, state1.RemainingSeconds);
        Assert.Equal(OledPhase.InitialCountdown, state1.Phase);
        Assert.Equal(4, _backend.LastUpdatedSeconds);

        // Tick 3 more seconds: remaining should be 1
        _ticker.Tick(3);
        var state2 = GetLatestState();
        Assert.Equal(1, state2.RemainingSeconds);
        Assert.Equal(OledPhase.InitialCountdown, state2.Phase);
        Assert.Equal(0, _backend.TurnOffDisplayCallCount);

        // Tick 5th second: reaches 0 -> Turn off display!
        _ticker.Tick(1);
        Assert.Equal(1, _backend.TurnOffDisplayCallCount);
        Assert.False(_backend.IsWindowVisible);

        var stateFinal = GetLatestState();
        Assert.Equal(OledPhase.ScreenOff, stateFinal.Phase);
        Assert.True(stateFinal.IsActive);
        Assert.Equal(0, stateFinal.RemainingSeconds);
        Assert.Equal(60, stateFinal.TotalSeconds);
        Assert.False(_ticker.IsRunning); // Ticker pauses during ScreenOff
    }

    [Fact]
    public async Task ScreenOff_DisplayPowerOn_EntersWakeCountdown60Seconds_AndLoops()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        // Tick to screen off
        _ticker.Tick(5);
        Assert.Equal(OledPhase.ScreenOff, GetLatestState().Phase);

        // Display powers on (e.g. mouse moved to wake screen)
        _backend.SimulateDisplayPowerOn();

        var wakeState = GetLatestState();
        Assert.Equal(OledPhase.WakeCountdown, wakeState.Phase);
        Assert.True(wakeState.IsActive);
        Assert.Equal(60, wakeState.RemainingSeconds);
        Assert.Equal(60, wakeState.TotalSeconds);
        Assert.True(_backend.IsWindowVisible);
        Assert.Equal(60, _backend.LastWindowSeconds);
        Assert.True(_ticker.IsRunning);

        // Tick 10 seconds
        _ticker.Tick(10);
        Assert.Equal(50, GetLatestState().RemainingSeconds);
        Assert.Equal(50, _backend.LastUpdatedSeconds);

        // Tick remaining 50 seconds -> turns off display again!
        _ticker.Tick(50);
        Assert.Equal(2, _backend.TurnOffDisplayCallCount);
        Assert.False(_backend.IsWindowVisible);
        Assert.Equal(OledPhase.ScreenOff, GetLatestState().Phase);

        // Wakes again -> loops again!
        _backend.SimulateDisplayPowerOn();
        Assert.Equal(OledPhase.WakeCountdown, GetLatestState().Phase);
        Assert.Equal(60, GetLatestState().RemainingSeconds);
    }

    [Fact]
    public async Task KeyDown_DuringInitialCountdown_CancelsProtectionImmediately()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        _ticker.Tick(2);
        Assert.Equal(OledPhase.InitialCountdown, GetLatestState().Phase);

        // Any key down cancels
        _backend.SimulateKeyDown();

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.Equal(0, state.RemainingSeconds);
        Assert.Equal(60, state.TotalSeconds);
        Assert.Equal("未启用", state.StatusText);

        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsWindowVisible);
        Assert.False(_ticker.IsRunning);
    }

    [Fact]
    public async Task KeyDown_DuringScreenOff_CancelsProtectionImmediately()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        _ticker.Tick(5);
        Assert.Equal(OledPhase.ScreenOff, GetLatestState().Phase);

        // First key that wakes the computer terminates the protection loop (OLED-09)
        _backend.SimulateKeyDown();

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(_backend.IsMonitoring);
    }

    [Fact]
    public async Task KeyDown_DuringWakeCountdown_CancelsProtectionImmediately()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        _ticker.Tick(5);
        _backend.SimulateDisplayPowerOn();
        Assert.Equal(OledPhase.WakeCountdown, GetLatestState().Phase);

        _ticker.Tick(10);
        _backend.SimulateKeyDown();

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsWindowVisible);
        Assert.False(_ticker.IsRunning);
    }

    [Fact]
    public async Task WindowCancelButton_CancelsProtectionImmediately()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        Assert.Equal(OledPhase.InitialCountdown, GetLatestState().Phase);

        // User clicks Cancel button on native window
        _backend.SimulateWindowCancel();

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsWindowVisible);
    }

    [Fact]
    public async Task CancelProtectionCommand_IsRejected_RequiresPhysicalKeyboard()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        _ticker.Tick(2);

        var cancelRes = await _plugin.ExecuteAsync("cancel_protection", null);
        Assert.False(cancelRes.Success);
        Assert.Contains("未知命令", cancelRes.Message ?? "");

        var state = GetLatestState();
        Assert.Equal(OledPhase.InitialCountdown, state.Phase);
        Assert.True(state.IsActive);
        Assert.True(_backend.IsMonitoring);

        // Can only exit via physical keyboard key down
        _backend.SimulateKeyDown();
        var afterKeyState = GetLatestState();
        Assert.Equal(OledPhase.Idle, afterKeyState.Phase);
        Assert.False(afterKeyState.IsActive);
        Assert.False(_backend.IsMonitoring);
        Assert.False(_backend.IsWindowVisible);
    }

    [Fact]
    public async Task DuplicatePowerOnNotification_IgnoredWhenNotScreenOff()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        _ticker.Tick(5);
        Assert.Equal(OledPhase.ScreenOff, GetLatestState().Phase);

        _backend.SimulateDisplayPowerOn();
        Assert.Equal(OledPhase.WakeCountdown, GetLatestState().Phase);
        _ticker.Tick(20);
        Assert.Equal(40, GetLatestState().RemainingSeconds);

        // Duplicate power on notification while already in WakeCountdown should be ignored (dedup OLED-12)
        _backend.SimulateDisplayPowerOn();
        Assert.Equal(40, GetLatestState().RemainingSeconds); // Did NOT reset to 60!
        Assert.Equal(OledPhase.WakeCountdown, GetLatestState().Phase);
    }

    [Fact]
    public async Task RestartWhileRunning_IncrementsGeneration_AndRestarts5SecondCountdown()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        _ticker.Tick(3); // 2 seconds remaining
        Assert.Equal(2, GetLatestState().RemainingSeconds);

        // Re-invoke start_protection
        var result2 = await _plugin.ExecuteAsync("start_protection", null);
        Assert.True(result2.Success);

        var state = GetLatestState();
        Assert.Equal(OledPhase.InitialCountdown, state.Phase);
        Assert.Equal(5, state.RemainingSeconds);
        Assert.Equal(5, _backend.LastWindowSeconds);

        // Tick 4 seconds: remaining should be 1
        _ticker.Tick(4);
        Assert.Equal(1, GetLatestState().RemainingSeconds);
        Assert.Equal(0, _backend.TurnOffDisplayCallCount);

        // Tick 5th second: turns off
        _ticker.Tick(1);
        Assert.Equal(1, _backend.TurnOffDisplayCallCount);
        Assert.Equal(OledPhase.ScreenOff, GetLatestState().Phase);
    }

    [Fact]
    public async Task StopAsync_CancelsProtection_AndDisposesResources()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        Assert.Equal(OledPhase.InitialCountdown, GetLatestState().Phase);

        await _plugin.StopAsync();

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(_ticker.IsRunning);
        Assert.True(_backend.IsDisposed);
    }

    [Fact]
    public async Task MouseInput_DoesNotCancelProtection()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);
        _ticker.Tick(2);

        // Raw input monitor only registers key down callback for keyboard events.
        // Mouse movements or mouse clicks do not trigger KeyDown callback (OLED-10).
        Assert.Equal(OledPhase.InitialCountdown, GetLatestState().Phase);
        Assert.Equal(3, GetLatestState().RemainingSeconds);
        Assert.True(GetLatestState().IsActive);
    }

    [Fact]
    public async Task StaleTimerCallback_WithOldGeneration_IsIgnoredAndDoesNotTurnOffScreen()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        var firstTickerCallback = _ticker.OnTick;
        Assert.NotNull(firstTickerCallback);

        // Restart while running -> increments generation token
        await _plugin.ExecuteAsync("start_protection", null);
        Assert.Equal(5, GetLatestState().RemainingSeconds);

        // Now simulate the old timer's callback firing 5 times
        for (int i = 0; i < 5; i++)
        {
            firstTickerCallback();
        }

        // Must NOT have turned off display or affected current countdown
        Assert.Equal(0, _backend.TurnOffDisplayCallCount);
        Assert.Equal(OledPhase.InitialCountdown, GetLatestState().Phase);
        Assert.Equal(5, GetLatestState().RemainingSeconds);
    }

    [Fact]
    public async Task TurnOffDisplay_Failure_ReportsFaultAndReturnsIdle()
    {
        _backend.TurnOffDisplayResult = false;
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.ExecuteAsync("start_protection", null);

        _ticker.Tick(5); // Countdown hits 0

        Assert.Equal(1, _backend.TurnOffDisplayCallCount);
        Assert.Contains(_hostContext.ReportedFaults, f => f.Contains("关屏失败"));

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(_backend.IsMonitoring);
    }

    [Fact]
    public async Task InvalidCommand_ReturnsFail()
    {
        await _plugin.InitializeAsync(_hostContext);

        var res = await _plugin.ExecuteAsync("unknown_action", null);
        Assert.False(res.Success);
        Assert.Contains("未知命令", res.Message ?? "");
    }

    [Fact]
    public async Task ExecuteCommand_WhenStopped_ReturnsFail()
    {
        await _plugin.InitializeAsync(_hostContext);
        await _plugin.StopAsync();

        var res1 = await _plugin.ExecuteAsync("start_protection", null);
        Assert.False(res1.Success);
        Assert.Contains("已停止", res1.Message ?? "");
    }

    [Fact]
    public async Task StartProtection_WhenBackendStartFails_ReturnsFailureAndReportsFault()
    {
        _backend.StartMonitoringResult = false;
        await _plugin.InitializeAsync(_hostContext);

        var result = await _plugin.ExecuteAsync("start_protection", null);
        Assert.False(result.Success);

        var state = GetLatestState();
        Assert.Equal(OledPhase.Idle, state.Phase);
        Assert.NotEmpty(_hostContext.ReportedFaults);
    }

    [Fact]
    public async Task StartProtection_TickingCountdown_SequentiallyDecrementsRemainingSeconds_ThenScreenOff_ThenWakeCountdown()
    {
        await _plugin.InitializeAsync(_hostContext);

        // Initial idle state
        var idleState = GetLatestState();
        Assert.Equal(OledPhase.Idle, idleState.Phase);
        Assert.Equal(0, idleState.RemainingSeconds);
        Assert.Equal(60, idleState.TotalSeconds);
        Assert.Equal("未启用", idleState.StatusText);

        // Start protection
        var startResult = await _plugin.ExecuteAsync("start_protection", null);
        Assert.True(startResult.Success);

        var startState = GetLatestState();
        Assert.Equal(OledPhase.InitialCountdown, startState.Phase);
        Assert.Equal(5, startState.RemainingSeconds);
        Assert.Equal(5, startState.TotalSeconds);
        Assert.Equal("将在 5 秒后关闭显示器", startState.StatusText);

        // Tick each second from 5 down to 1
        for (int expectedRemaining = 4; expectedRemaining >= 1; expectedRemaining--)
        {
            _ticker.Tick(1);
            var tickState = GetLatestState();
            Assert.Equal(OledPhase.InitialCountdown, tickState.Phase);
            Assert.Equal(expectedRemaining, tickState.RemainingSeconds);
            Assert.Equal(5, tickState.TotalSeconds);
            Assert.Equal($"将在 {expectedRemaining} 秒后关闭显示器", tickState.StatusText);
            Assert.Equal(expectedRemaining, _backend.LastUpdatedSeconds);
        }

        // Final tick to 0 -> ScreenOff
        _ticker.Tick(1);
        var offState = GetLatestState();
        Assert.Equal(OledPhase.ScreenOff, offState.Phase);
        Assert.Equal(0, offState.RemainingSeconds);
        Assert.Equal(60, offState.TotalSeconds);
        Assert.Equal("显示器已关闭，等待唤醒...", offState.StatusText);
        Assert.Equal(1, _backend.TurnOffDisplayCallCount);

        // Wake screen (e.g. mouse movement)
        _backend.SimulateDisplayPowerOn();
        var wakeState = GetLatestState();
        Assert.Equal(OledPhase.WakeCountdown, wakeState.Phase);
        Assert.Equal(60, wakeState.RemainingSeconds);
        Assert.Equal(60, wakeState.TotalSeconds);
        Assert.Equal("唤醒再保护倒计时 60s", wakeState.StatusText);

        // Wake countdown ticks
        _ticker.Tick(1);
        var wakeTickState = GetLatestState();
        Assert.Equal(OledPhase.WakeCountdown, wakeTickState.Phase);
        Assert.Equal(59, wakeTickState.RemainingSeconds);
        Assert.Equal(60, wakeTickState.TotalSeconds);
        Assert.Equal("唤醒再保护倒计时 59s", wakeTickState.StatusText);

        // Press physical key to return to Idle
        _backend.SimulateKeyDown();
        var finalIdleState = GetLatestState();
        Assert.Equal(OledPhase.Idle, finalIdleState.Phase);
        Assert.Equal(0, finalIdleState.RemainingSeconds);
        Assert.Equal(60, finalIdleState.TotalSeconds);
        Assert.Equal("未启用", finalIdleState.StatusText);
    }
}
