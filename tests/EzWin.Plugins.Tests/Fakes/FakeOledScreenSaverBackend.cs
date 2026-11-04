using EzWin.Plugin.OledScreenSaver.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeOledScreenSaverBackend : IOledScreenSaverBackend
{
    public bool StartMonitoringResult { get; set; } = true;
    public bool ShowCountdownWindowResult { get; set; } = true;
    public bool TurnOffDisplayResult { get; set; } = true;

    public bool IsMonitoring { get; private set; }
    public bool IsWindowVisible { get; private set; }
    public int LastWindowSeconds { get; private set; }
    public int LastUpdatedSeconds { get; private set; }
    public int TurnOffDisplayCallCount { get; private set; }
    public bool IsDisposed { get; private set; }

    public Action? OnKeyDown { get; private set; }
    public Action? OnDisplayPowerOn { get; private set; }
    public Action? OnWindowCancel { get; private set; }

    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn)
    {
        if (!StartMonitoringResult)
        {
            return false;
        }

        OnKeyDown = onKeyDown;
        OnDisplayPowerOn = onDisplayPowerOn;
        IsMonitoring = true;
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
        if (!ShowCountdownWindowResult)
        {
            return false;
        }

        IsWindowVisible = true;
        LastWindowSeconds = seconds;
        LastUpdatedSeconds = seconds;
        OnWindowCancel = onCancel;
        return true;
    }

    public void UpdateCountdownWindow(int remainingSeconds)
    {
        LastUpdatedSeconds = remainingSeconds;
    }

    public void HideCountdownWindow()
    {
        IsWindowVisible = false;
        OnWindowCancel = null;
    }

    public bool TurnOffDisplay()
    {
        TurnOffDisplayCallCount++;
        return TurnOffDisplayResult;
    }

    public void Dispose()
    {
        IsDisposed = true;
        StopMonitoring();
        HideCountdownWindow();
    }

    // Helper simulation methods for tests
    public void SimulateKeyDown()
    {
        OnKeyDown?.Invoke();
    }

    public void SimulateDisplayPowerOn()
    {
        OnDisplayPowerOn?.Invoke();
    }

    public void SimulateWindowCancel()
    {
        OnWindowCancel?.Invoke();
    }
}

public class TestOledTicker : IOledTicker
{
    public Action? OnTick { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsDisposed { get; private set; }

    public void Start(TimeSpan interval, Action onTick)
    {
        OnTick = onTick;
        IsRunning = true;
    }

    public void Stop()
    {
        IsRunning = false;
    }

    public void Dispose()
    {
        IsDisposed = true;
        Stop();
    }

    public void Tick(int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            if (IsRunning && OnTick != null)
            {
                OnTick();
            }
        }
    }
}
