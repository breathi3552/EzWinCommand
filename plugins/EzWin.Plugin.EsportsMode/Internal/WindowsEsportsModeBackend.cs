using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace EzWin.Plugin.EsportsMode.Internal;

[SupportedOSPlatform("windows")]
public class WindowsEsportsModeBackend : IEsportsModeBackend
{
    public string? DetectSteamPath()
    {
        try
        {
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", writable: false)
                              ?? Registry.LocalMachine.OpenSubKey(@"Software\Valve\Steam", writable: false)
                              ?? Registry.LocalMachine.OpenSubKey(@"Software\Wow6432Node\Valve\Steam", writable: false);

            if (steamKey != null)
            {
                var steamExe = steamKey.GetValue("SteamExe") as string;
                if (!string.IsNullOrWhiteSpace(steamExe) && File.Exists(steamExe))
                {
                    return steamExe;
                }

                var steamPath = steamKey.GetValue("SteamPath") as string;
                if (!string.IsNullOrWhiteSpace(steamPath))
                {
                    var exeInPath = Path.Combine(steamPath, "steam.exe");
                    if (File.Exists(exeInPath))
                    {
                        return exeInPath;
                    }
                }
            }
        }
        catch
        {
            // Ignore registry read errors
        }

        // Check common default paths
        var defaultPath = @"C:\Program Files (x86)\Steam\steam.exe";
        if (File.Exists(defaultPath))
        {
            return defaultPath;
        }

        var defaultPath64 = @"C:\Program Files\Steam\steam.exe";
        if (File.Exists(defaultPath64))
        {
            return defaultPath64;
        }

        return null;
    }

    public bool ValidateYyUriHandler(out string? resolvedPath, out string? errorMessage)
    {
        resolvedPath = null;
        errorMessage = null;

        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(@"yy\shell\open\command", writable: false)
                         ?? Registry.CurrentUser.OpenSubKey(@"Software\Classes\yy\shell\open\command", writable: false)
                         ?? Registry.LocalMachine.OpenSubKey(@"Software\Classes\yy\shell\open\command", writable: false);

            if (key == null)
            {
                errorMessage = "系统未注册 'yy' 协议（注册表项 HKEY_CLASSES_ROOT\\yy\\shell\\open\\command 不存在）。";
                return false;
            }

            var rawCommand = key.GetValue(string.Empty) as string;
            if (string.IsNullOrWhiteSpace(rawCommand))
            {
                errorMessage = "协议 'yy' 注册表打开命令模板为空。";
                return false;
            }

            if (!rawCommand.Contains("%1"))
            {
                errorMessage = $"协议 'yy' 注册表打开命令缺失 '%1' 参数占位符: {rawCommand}";
                return false;
            }

            resolvedPath = ExtractExecutablePath(rawCommand);
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                errorMessage = $"协议 'yy' 关联的可执行文件不存在: {resolvedPath}";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"检查协议 'yy' 注册表时发生异常: {ex.Message}";
            return false;
        }
    }

    public bool OpenUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true
            };

            var proc = Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool LaunchProcess(string executablePath, string? arguments = null, string? workingDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return false;
        }

        try
        {
            var workDir = workingDirectory;
            if (string.IsNullOrWhiteSpace(workDir))
            {
                workDir = Path.GetDirectoryName(executablePath) ?? string.Empty;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments ?? string.Empty,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            var proc = Process.Start(startInfo);
            return proc != null;
        }
        catch
        {
            return false;
        }
    }

    public bool IsProcessRunning(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        try
        {
            var procs = Process.GetProcessesByName(processName);
            var running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return running;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout && !cancellationToken.IsCancellationRequested)
        {
            if (IsProcessRunning(processName))
            {
                return true;
            }

            try
            {
                await Task.Delay(250, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return IsProcessRunning(processName);
    }

    public int TerminateProcessesByName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;

        int terminated = 0;
        try
        {
            var procs = Process.GetProcessesByName(processName);
            foreach (var proc in procs)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(1000);
                        terminated++;
                    }
                }
                catch
                {
                    // Ignore access denied or already exited
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore error enumerating processes
        }

        return terminated;
    }

    private static string? ExtractExecutablePath(string rawCommand)
    {
        var trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('\"'))
        {
            var closingQuote = trimmed.IndexOf('\"', 1);
            if (closingQuote > 1)
            {
                return trimmed.Substring(1, closingQuote - 1);
            }
        }

        var spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx > 0)
        {
            return trimmed.Substring(0, spaceIdx);
        }

        return trimmed;
    }
}
