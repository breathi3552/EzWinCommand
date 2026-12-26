using EzWin.Plugin.OledScreenSaver.Internal;

namespace EzWin.Plugins.Tests.Fakes;

internal sealed class FakeOledClock
{
    public Action? PendingTick { get; private set; }
    private TimeSpan _interval;
    private TimeSpan _untilTick;

    public IOledTicker CreateTicker() => new Ticker(this);

    public void AdvanceSeconds(int seconds)
    {
        var elapsed = TimeSpan.FromSeconds(seconds);
        while (PendingTick is { } tick && elapsed >= _untilTick)
        {
            elapsed -= _untilTick;
            _untilTick = _interval;
            tick();
        }
        if (PendingTick is not null) _untilTick -= elapsed;
    }

    private sealed class Ticker(FakeOledClock clock) : IOledTicker
    {
        public void Start(TimeSpan interval, Action onTick)
        {
            clock._untilTick = clock._interval = interval;
            clock.PendingTick = onTick;
        }

        public void Stop() => clock.PendingTick = null;
        public void Dispose() => Stop();
    }
}

internal sealed class FakeOledScreenSaverBackend : IOledScreenSaverBackend
{
    public Action? KeyDown { get; private set; }
    public Action? PoweredOn { get; private set; }
    public Action? CancelWindow { get; private set; }
    public int? CountdownWindow { get; private set; }
    public int PowerOffRequests { get; private set; }
    public bool CanShowWindow { get; set; } = true;
    public bool CanPowerOff { get; set; } = true;

    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn)
    {
        KeyDown = onKeyDown;
        PoweredOn = onDisplayPowerOn;
        return true;
    }

    public void StopMonitoring()
    {
        KeyDown = null;
        PoweredOn = null;
    }

    public bool ShowCountdownWindow(int seconds, Action onCancel)
    {
        if (!CanShowWindow) return false;
        CountdownWindow = seconds;
        CancelWindow = onCancel;
        return true;
    }

    public void UpdateCountdownWindow(int remainingSeconds) => CountdownWindow = remainingSeconds;

    public void HideCountdownWindow()
    {
        CountdownWindow = null;
        CancelWindow = null;
    }

    public bool TurnOffDisplay()
    {
        PowerOffRequests++;
        return CanPowerOff;
    }

    public void Dispose()
    {
        StopMonitoring();
        HideCountdownWindow();
    }
}
