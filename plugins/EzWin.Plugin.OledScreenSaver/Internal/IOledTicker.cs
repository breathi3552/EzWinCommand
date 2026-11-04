namespace EzWin.Plugin.OledScreenSaver.Internal;

/// <summary>
/// 计时驱动抽象，用于解耦系统定时器，使单元测试能够瞬时且精确地推进时间。
/// </summary>
public interface IOledTicker : IDisposable
{
    void Start(TimeSpan interval, Action onTick);
    void Stop();
}

public sealed class SystemTimerTicker : IOledTicker
{
    private System.Threading.Timer? _timer;
    private Action? _callback;

    public void Start(TimeSpan interval, Action onTick)
    {
        _callback = onTick;
        _timer = new System.Threading.Timer(_ => _callback?.Invoke(), null, interval, interval);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose()
    {
        Stop();
    }
}
