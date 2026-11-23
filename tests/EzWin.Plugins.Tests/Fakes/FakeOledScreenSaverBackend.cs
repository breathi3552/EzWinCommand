using EzWin.Plugin.OledScreenSaver.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeOledTicker : IOledTicker
{
    private Action? _onTick;

    public bool IsRunning { get; private set; }
    public TimeSpan Interval { get; private set; }
    public bool IsDisposed { get; private set; }

    public void Start(TimeSpan interval, Action onTick)
    {
        Interval = interval;
        _onTick = onTick;
        IsRunning = true;
    }

    public void Stop()
    {
        IsRunning = false;
    }

    public void Tick()
    {
        if (IsRunning)
        {
            _onTick?.Invoke();
        }
    }

    public void Dispose()
    {
        IsDisposed = true;
        Stop();
    }
}

public class FakeOledScreenSaverBackend : IOledScreenSaverBackend
{
    public bool IsMonitoring { get; private set; }
    public Action? OnKeyDown { get; private set; }
    public Action? OnDisplayPowerOn { get; private set; }

    public bool IsCountdownWindowVisible { get; private set; }
    public int CountdownWindowSeconds { get; private set; }
    public int LastUpdatedCountdownSeconds { get; private set; }
    public Action? OnCancelCountdown { get; private set; }

    public List<DateTime> TurnOffDisplayCalls { get; } = new();
    public bool StartMonitoringReturnValue { get; set; } = true;
    public bool ShowCountdownWindowReturnValue { get; set; } = true;
    public bool TurnOffDisplayReturnValue { get; set; } = true;
    public bool IsDisposed { get; private set; }

    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn)
    {
        if (!StartMonitoringReturnValue)
        {
            return false;
        }

        IsMonitoring = true;
        OnKeyDown = onKeyDown;
        OnDisplayPowerOn = onDisplayPowerOn;
        return true;
    }

    public void StopMonitoring()
    {
        IsMonitoring = false;
        OnKeyDown = null;
        OnDisplayPowerOn = null;
    }

    public bool ShowCountdownWindow(int seconds, Action onCancel)
    {
        if (!ShowCountdownWindowReturnValue)
        {
            return false;
        }

        IsCountdownWindowVisible = true;
        CountdownWindowSeconds = seconds;
        LastUpdatedCountdownSeconds = seconds;
        OnCancelCountdown = onCancel;
        return true;
    }

    public void UpdateCountdownWindow(int remainingSeconds)
    {
        LastUpdatedCountdownSeconds = remainingSeconds;
    }

    public void HideCountdownWindow()
    {
        IsCountdownWindowVisible = false;
        OnCancelCountdown = null;
    }

    public bool TurnOffDisplay()
    {
        TurnOffDisplayCalls.Add(DateTime.UtcNow);
        return TurnOffDisplayReturnValue;
    }

    public void Dispose()
    {
        IsDisposed = true;
        StopMonitoring();
        HideCountdownWindow();
    }
}
