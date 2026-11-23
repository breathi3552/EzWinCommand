using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace EzWin.Plugin.ApplicationLauncher.Internal;

[SupportedOSPlatform("windows")]
public class WindowsProcessLauncherBackend : IProcessLauncherBackend
{
    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath)
    {
        return ValidateUriHandler(uriScheme, out resolvedExecutablePath, out _);
    }

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath, out string? errorMessage)
    {
        resolvedExecutablePath = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(uriScheme))
        {
            errorMessage = "URI 协议名不能为空。";
            return false;
        }

        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"{uriScheme}\shell\open\command", writable: false)
                         ?? Registry.CurrentUser.OpenSubKey($@"Software\Classes\{uriScheme}\shell\open\command", writable: false)
                         ?? Registry.LocalMachine.OpenSubKey($@"Software\Classes\{uriScheme}\shell\open\command", writable: false);

            if (key == null)
            {
                errorMessage = $"系统未注册 '{uriScheme}' 协议（注册表项 HKEY_CLASSES_ROOT\\{uriScheme}\\shell\\open\\command 不存在）。";
                return false;
            }

            var rawCommand = key.GetValue(string.Empty) as string;
            if (string.IsNullOrWhiteSpace(rawCommand))
            {
                errorMessage = $"协议 '{uriScheme}' 注册表打开命令模板为空。";
                return false;
            }

            if (!rawCommand.Contains("%1"))
            {
                errorMessage = $"协议 '{uriScheme}' 注册表打开命令缺失 '%1' 参数占位符，无法向应用传递 URI: {rawCommand}";
                return false;
            }

            resolvedExecutablePath = ExtractExecutablePath(rawCommand);
            if (string.IsNullOrWhiteSpace(resolvedExecutablePath) || !File.Exists(resolvedExecutablePath))
            {
                errorMessage = $"协议 '{uriScheme}' 关联的可执行文件不存在: {resolvedExecutablePath}";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"检查协议 '{uriScheme}' 注册表时发生异常: {ex.Message}";
            return false;
        }
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return new ProcessLaunchResult(false, Error: "Executable path is empty");
        }

        if (!File.Exists(executablePath))
        {
            return new ProcessLaunchResult(false, Error: $"Executable file not found: {executablePath}");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments ?? string.Empty,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            var proc = Process.Start(startInfo);
            return new ProcessLaunchResult(proc != null, proc?.Id, proc == null ? "Process.Start returned null" : null);
        }
        catch (Exception ex)
        {
            return new ProcessLaunchResult(false, Error: ex.Message);
        }
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return new ProcessLaunchResult(false, Error: "URI is empty");
        }

        var colonIdx = uri.IndexOf(':');
        if (colonIdx <= 0)
        {
            return new ProcessLaunchResult(false, Error: "Invalid URI scheme");
        }

        var scheme = uri.Substring(0, colonIdx);
        if (!ValidateUriHandler(scheme, out _))
        {
            return new ProcessLaunchResult(false, Error: $"No registered valid handler for URI scheme '{scheme}'");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true
            };

            var proc = Process.Start(startInfo);
            return new ProcessLaunchResult(true, proc?.Id);
        }
        catch (Exception ex)
        {
            return new ProcessLaunchResult(false, Error: ex.Message);
        }
    }

    public bool IsProcessRunning(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var cleanName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        try
        {
            var processes = Process.GetProcessesByName(cleanName);
            var isRunning = processes.Length > 0;
            foreach (var p in processes)
            {
                p.Dispose();
            }
            return isRunning;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var startTime = DateTime.UtcNow;
        while (!cancellationToken.IsCancellationRequested && DateTime.UtcNow - startTime < timeout)
        {
            if (IsProcessRunning(processName))
            {
                return true;
            }

            try
            {
                await Task.Delay(150, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return IsProcessRunning(processName);
    }

    public int TerminateProcessByName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;

        var cleanName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        int count = 0;
        try
        {
            var processes = Process.GetProcessesByName(cleanName);
            foreach (var p in processes)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill(true);
                        p.WaitForExit(3000);
                        count++;
                    }
                }
                catch
                {
                    // Ignore process that already exited or access denied
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // Ignore error enumerating processes
        }

        return count;
    }

    private static string? ExtractExecutablePath(string rawCommand)
    {
        var trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('\"'))
        {
            var secondQuote = trimmed.IndexOf('\"', 1);
            if (secondQuote > 1)
            {
                return trimmed.Substring(1, secondQuote - 1);
            }
        }

        var spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx > 0)
        {
            var potentialPath = trimmed.Substring(0, spaceIdx);
            if (File.Exists(potentialPath))
            {
                return potentialPath;
            }
        }

        return trimmed;
    }
}
