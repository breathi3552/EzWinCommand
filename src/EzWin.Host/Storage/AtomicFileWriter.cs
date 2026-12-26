using System.Text;

namespace EzWin.Host.Storage;

public static class AtomicFileWriter
{
    private const int MaxRetries = 10;
    private const int RetryDelayMs = 25;

    public static void WriteAllText(string filePath, string content, Encoding? encoding = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(content);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempFile = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        encoding ??= new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        try
        {
            File.WriteAllText(tempFile, content, encoding);

            for (int i = 0; i < MaxRetries; i++)
            {
                try
                {
                    // 临时文件与目标同目录，单次重命名保证读取者只看到完整的新旧版本。
                    File.Move(tempFile, filePath, overwrite: true);
                    return;
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 && i < MaxRetries - 1)
                {
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }
}
