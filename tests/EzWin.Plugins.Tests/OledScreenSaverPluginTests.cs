using EzWin.Plugin.OledScreenSaver;
using EzWin.PluginAbstractions;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class OledScreenSaverPluginTests
{
    private readonly FakeOledScreenSaverBackend _windows = new();
    private readonly FakeOledClock _clock = new();
    private readonly TestPluginHostContext _host = new();

    [Fact]
    public async Task Start_is_the_only_remote_action_and_power_off_repeats_after_each_wake()
    {
        IPlugin plugin = new OledScreenSaverPlugin(_windows, _clock.CreateTicker);
        await plugin.InitializeAsync(_host, default);
        Assert.Equal("start_protection", Assert.Single(plugin.Describe().Commands).Id);
        Assert.True((await plugin.ExecuteAsync("start_protection", null, default)).Success);
        AssertCountdown(5);
        var previousWindowCancel = _windows.CancelWindow!;

        _clock.AdvanceSeconds(4);
        AssertCountdown(1);
        Assert.Equal(0, _windows.PowerOffRequests);
        _clock.AdvanceSeconds(1);
        Assert.Equal(1, _windows.PowerOffRequests);
        Assert.Null(_windows.CountdownWindow);

        // Windows reports the monitor lighting up, including for a mouse wake.
        _windows.PoweredOn!();
        AssertCountdown(60);
        _clock.AdvanceSeconds(59);
        _windows.PoweredOn!(); // Duplicate notification must not restart the countdown.
        previousWindowCancel(); // A closed window cannot cancel the new one.
        AssertCountdown(1);
        Assert.Equal(1, _windows.PowerOffRequests);
        _clock.AdvanceSeconds(1);
        Assert.Equal(2, _windows.PowerOffRequests);

        _windows.PoweredOn!();
        AssertCountdown(60);
        _clock.AdvanceSeconds(60);
        Assert.Equal(3, _windows.PowerOffRequests);
    }

    [Theory]
    [InlineData("key", 0)]
    [InlineData("wake-key", 1)]
    [InlineData("window", 0)]
    [InlineData("stop", 0)]
    public async Task Cancellation_releases_resources_and_blocks_queued_power_work(string source, int poweredOff)
    {
        var plugin = await StartAsync();
        var tick = _clock.PendingTick!;
        var wake = _windows.PoweredOn!;
        if (source == "wake-key") _clock.AdvanceSeconds(5);
        else _clock.AdvanceSeconds(4);

        if (source == "stop") await plugin.StopAsync(default);
        else if (source == "window") _windows.CancelWindow!();
        else _windows.KeyDown!();
        tick();
        wake();
        _clock.AdvanceSeconds(60);

        AssertInactive();
        Assert.Equal(poweredOff, _windows.PowerOffRequests);
        if (source == "stop")
        {
            await plugin.InitializeAsync(_host, default);
            Assert.True((await plugin.ExecuteAsync("start_protection", null, default)).Success);
            AssertCountdown(5);
            _clock.AdvanceSeconds(5);
            Assert.Equal(1, _windows.PowerOffRequests);
        }
    }

    [Fact]
    public async Task Reentry_restarts_the_five_seconds_without_delivering_a_previous_timer()
    {
        var plugin = await StartAsync();
        _clock.AdvanceSeconds(4);
        var oldTick = _clock.PendingTick!;
        var oldKeyDown = _windows.KeyDown!;

        Assert.True((await plugin.ExecuteAsync("start_protection", null, default)).Success);
        oldTick();
        oldKeyDown();
        AssertCountdown(5);
        _clock.AdvanceSeconds(4);
        Assert.Equal(0, _windows.PowerOffRequests);
        _clock.AdvanceSeconds(1);
        Assert.Equal(1, _windows.PowerOffRequests);
    }

    [Theory]
    [InlineData(false, "OLED_START_FAILED", 0)]
    [InlineData(true, null, 1)]
    public async Task Platform_failure_does_not_leave_a_hidden_or_repeating_run(bool windowWorks, string? error, int requests)
    {
        _windows.CanShowWindow = windowWorks;
        _windows.CanPowerOff = false;
        IPlugin plugin = new OledScreenSaverPlugin(_windows, _clock.CreateTicker);
        await plugin.InitializeAsync(_host, default);
        var result = await plugin.ExecuteAsync("start_protection", null, default);
        Assert.Equal(error, result.ErrorCode);

        _clock.AdvanceSeconds(5);

        AssertInactive();
        Assert.Equal(requests, _windows.PowerOffRequests);
    }

    private async Task<IPlugin> StartAsync()
    {
        IPlugin plugin = new OledScreenSaverPlugin(_windows, _clock.CreateTicker);
        await plugin.InitializeAsync(_host, default);
        Assert.True((await plugin.ExecuteAsync("start_protection", null, default)).Success);
        return plugin;
    }

    private void AssertCountdown(int seconds)
    {
        Assert.Equal(seconds, _windows.CountdownWindow);
        Assert.Equal(seconds, _host.State.GetProperty("remainingSeconds").GetInt32());
    }

    private void AssertInactive()
    {
        Assert.False(_host.State.GetProperty("isActive").GetBoolean());
        Assert.Null(_windows.CountdownWindow);
        Assert.Null(_windows.KeyDown);
        Assert.Null(_clock.PendingTick);
    }
}
