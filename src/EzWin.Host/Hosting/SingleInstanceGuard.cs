namespace EzWin.Host.Hosting;

public interface ISingleInstanceGuard : IDisposable
{
    bool IsAcquired { get; }
    bool TryAcquire();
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

    public bool TryAcquire()
    {
        if (_hasHandle)
        {
            return true;
        }

        try
        {
            _mutex = new Mutex(initiallyOwned: true, _mutexName, out bool createdNew);
            if (!createdNew)
            {
                _mutex.Dispose();
                _mutex = null;
                _hasHandle = false;
                return false;
            }

            _hasHandle = true;
            return true;
        }
        catch
        {
            _hasHandle = false;
            return false;
        }
    }

    public void Release()
    {
        if (_hasHandle && _mutex != null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // Ignore failure on release
            }
            finally
            {
                _mutex.Dispose();
                _mutex = null;
                _hasHandle = false;
            }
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
