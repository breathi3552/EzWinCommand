using System.Text;

namespace EzWin.Host.Hosting;

public class FileLoggerProvider : ILoggerProvider
{
    private readonly string _filePath;
    private readonly long _maxFileSizeBytes;
    private readonly int _maxRetainedFiles;
    private readonly object _lock = new();
    private bool _disposed;

    public string FilePath => _filePath;

    public FileLoggerProvider(string filePath, long maxFileSizeBytes = 2 * 1024 * 1024, int maxRetainedFiles = 3)
    {
        _filePath = filePath;
        _maxFileSizeBytes = Math.Max(1024, maxFileSizeBytes);
        _maxRetainedFiles = Math.Max(1, maxRetainedFiles);

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(categoryName, this);
    }

    internal void WriteLog(string categoryName, LogLevel logLevel, string message, Exception? exception)
    {
        if (_disposed) return;

        var sb = new StringBuilder();
        sb.Append('[').Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] [");
        sb.Append(GetShortLogLevel(logLevel)).Append("] [");
        sb.Append(categoryName).Append("] ");
        sb.Append(message);

        if (exception != null)
        {
            sb.AppendLine().Append(exception);
        }

        var line = sb.ToString();

        lock (_lock)
        {
            try
            {
                CheckAndRotateFile();
                using var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream, Encoding.UTF8);
                writer.WriteLine(line);
            }
            catch
            {
                // Silently handle logging disk errors to avoid crashing application
            }
        }
    }

    private void CheckAndRotateFile()
    {
        if (!File.Exists(_filePath)) return;

        try
        {
            var info = new FileInfo(_filePath);
            if (info.Length < _maxFileSizeBytes) return;

            var dir = Path.GetDirectoryName(_filePath) ?? string.Empty;
            var fileName = Path.GetFileNameWithoutExtension(_filePath);
            var ext = Path.GetExtension(_filePath);

            for (var i = _maxRetainedFiles; i >= 1; i--)
            {
                var currentPath = Path.Combine(dir, $"{fileName}.{i}{ext}");
                if (i == _maxRetainedFiles)
                {
                    if (File.Exists(currentPath))
                    {
                        File.Delete(currentPath);
                    }
                }
                else
                {
                    var nextPath = Path.Combine(dir, $"{fileName}.{i + 1}{ext}");
                    if (File.Exists(currentPath))
                    {
                        File.Move(currentPath, nextPath, overwrite: true);
                    }
                }
            }

            var firstBackupPath = Path.Combine(dir, $"{fileName}.1{ext}");
            File.Move(_filePath, firstBackupPath, overwrite: true);
        }
        catch
        {
            // Rotation error fallback
        }
    }

    public static List<string> ReadTailLines(string filePath, int maxLines = 200)
    {
        var result = new List<string>();
        if (!File.Exists(filePath) || maxLines <= 0)
        {
            return result;
        }

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var queue = new Queue<string>(maxLines + 1);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                queue.Enqueue(line);
                if (queue.Count > maxLines)
                {
                    queue.Dequeue();
                }
            }

            result.AddRange(queue);
        }
        catch
        {
            // Fallback empty on read failure
        }

        return result;
    }

    private static string GetShortLogLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "NON"
    };

    public void Dispose()
    {
        _disposed = true;
    }

    private class FileLogger : ILogger
    {
        private readonly string _categoryName;
        private readonly FileLoggerProvider _provider;

        public FileLogger(string categoryName, FileLoggerProvider provider)
        {
            _categoryName = categoryName;
            _provider = provider;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            _provider.WriteLog(_categoryName, logLevel, message, exception);
        }
    }
}
