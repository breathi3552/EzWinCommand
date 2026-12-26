namespace EzWin.Host.Hosting;

public interface ISingleInstanceGuard : IDisposable
{
    bool IsAcquired { get; }
    bool TryAcquire(TimeSpan waitTimeout = default);
    void Release();
}

public class SingleInstanceGuard : ISingleInstanceGuard
{
    public const string DefaultMutexName = @"Local\EzWinCommand.Host.SingleInstance";

    private readonly string _mutexName;
    private Mutex? _mutex;
    private bool _hasHandle;
    private bool _disposed;

    public bool IsAcquired => _hasHandle;

    public SingleInstanceGuard(string mutexName = DefaultMutexName)
    {
        _mutexName = string.IsNullOrWhiteSpace(mutexName) ? DefaultMutexName : mutexName;
    }

    public bool TryAcquire(TimeSpan waitTimeout = default)
    {
        if (_hasHandle)
        {
            return true;
        }

        var deadline = waitTimeout > TimeSpan.Zero
            ? DateTime.UtcNow + waitTimeout
            : DateTime.UtcNow;

        while (true)
        {
            Mutex? candidate = null;
            try
            {
                // 只依赖命名对象的存活期，不跨线程持有 Mutex 所有权。
                candidate = new Mutex(initiallyOwned: false, _mutexName, out bool createdNew);
                if (createdNew)
                {
                    _mutex = candidate;
                    _hasHandle = true;
                    return true;
                }

                candidate.Dispose();
                candidate = null;
            }
            catch
            {
                try { candidate?.Dispose(); } catch { }
                _mutex = null;
                _hasHandle = false;
                return false;
            }

            if (DateTime.UtcNow >= deadline)
            {
                _mutex = null;
                _hasHandle = false;
                return false;
            }

            Thread.Sleep(40);
        }
    }

    public void Release()
    {
        if (_hasHandle && _mutex != null)
        {
            _mutex.Dispose();
            _mutex = null;
            _hasHandle = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Release();
        GC.SuppressFinalize(this);
    }
}
