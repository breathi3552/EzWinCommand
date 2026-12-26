using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace EzWin.Plugin.ApplicationLauncher.Internal;

[SupportedOSPlatform("windows")]
public class WindowsProcessLauncherBackend : IProcessLauncherBackend
{
    private readonly int _sessionId = GetCurrentSessionId();

    private static int GetCurrentSessionId()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath, out string? errorMessage)
    {
        resolvedExecutablePath = null;
        errorMessage = null;

        if (!Uri.CheckSchemeName(uriScheme)) return false;

        try
        {
            using var protocol = Registry.ClassesRoot.OpenSubKey(uriScheme, writable: false);
            using var key = protocol?.OpenSubKey(@"shell\open\command", writable: false);
            if (protocol?.GetValue("URL Protocol") == null || key == null)
            {
                errorMessage = $"系统未注册 '{uriScheme}' 协议。";
                return false;
            }

            var rawCommand = key.GetValue(string.Empty) as string;
            if (string.IsNullOrWhiteSpace(rawCommand))
            {
                errorMessage = $"协议 '{uriScheme}' 注册表打开命令模板为空。";
                return false;
            }

            if (!rawCommand.Contains("%1", StringComparison.Ordinal) &&
                !rawCommand.Contains("%L", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = $"协议 '{uriScheme}' 的打开命令不能接收 URI。";
            }

            resolvedExecutablePath = ExtractExecutablePath(Environment.ExpandEnvironmentVariables(rawCommand));
            if (string.IsNullOrWhiteSpace(resolvedExecutablePath) ||
                !Path.IsPathFullyQualified(resolvedExecutablePath) || !File.Exists(resolvedExecutablePath))
            {
                errorMessage = $"协议 '{uriScheme}' 关联的可执行文件不存在。";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            errorMessage = $"无法读取 '{uriScheme}' 协议的系统登记。";
            return false;
        }
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        if (!Path.IsPathFullyQualified(executablePath))
        {
            return new ProcessLaunchResult(false, Error: "受管应用的可执行文件必须使用完整路径。");
        }

        if (!File.Exists(executablePath))
        {
            return new ProcessLaunchResult(false, Error: "受管应用登记的可执行文件不存在。");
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

            using var proc = Process.Start(startInfo);
            return new ProcessLaunchResult(proc != null, proc?.Id, proc == null ? "Process.Start returned null" : null);
        }
        catch (Win32Exception ex)
        {
            return new ProcessLaunchResult(false, Error: $"Windows 无法启动此受管应用（{ex.NativeErrorCode}）。");
        }
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        // The caller has checked both the local URI allowlist and the registered handler.

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true
            };

            using var proc = Process.Start(startInfo);
            return new ProcessLaunchResult(true, proc?.Id);
        }
        catch (Win32Exception ex)
        {
            return new ProcessLaunchResult(false, Error: $"Windows 无法处理此协议链接（{ex.NativeErrorCode}）。");
        }
    }

    public bool IsProcessRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId == _sessionId && !process.HasExited) return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // The process may disappear before its handle can be inspected.
                }
            }
            return false;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    public async Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsProcessRunning(processName)) return true;
            var remaining = timeout - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(150, remaining.TotalMilliseconds)), cancellationToken);
        }
    }

    public async Task<ProcessTerminationResult> TerminateProcessByNameAsync(string processName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return new(0, $"无法查询进程 '{processName}'。");
        }

        var signalled = new List<Process>(processes.Length);
        int terminated = 0;
        string? error = null;
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (process.SessionId != _sessionId || process.HasExited) continue;
                    process.Kill(); // Close only the explicitly allowlisted process, not its children.
                    signalled.Add(process);
                }
                catch (InvalidOperationException)
                {
                    // The process has already exited.
                }
                catch (Win32Exception)
                {
                    error ??= $"无法结束进程 '{processName}' 的全部实例。";
                }
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            foreach (var process in signalled)
            {
                try
                {
                    if (!process.HasExited) await process.WaitForExitAsync(deadline.Token);
                    terminated++;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    error ??= $"进程 '{processName}' 未在 3 秒内退出。";
                }
                catch (Win32Exception)
                {
                    error ??= $"无法确认进程 '{processName}' 已退出。";
                }
            }
            return new(terminated, error);
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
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

        var spaceIdx = trimmed.AsSpan().IndexOfAny(' ', '\t');
        return spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
    }
}
