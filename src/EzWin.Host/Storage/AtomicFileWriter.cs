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
                    if (File.Exists(filePath))
                    {
                        File.Copy(tempFile, filePath, overwrite: true);
                    }
                    else
                    {
                        File.Move(tempFile, filePath);
                    }
                    return;
                }
                catch (Exception) when (i < MaxRetries - 1)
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
