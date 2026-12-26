using System.Diagnostics;
using System.IO;
using EzWin.Protocol;

namespace EzWin.Launcher;

/// <summary>
/// EzWinCommand 顶层统一启动器入口点（编译产物 EzWinCommand.exe）。
/// 正常启动时直接显示桌面，由桌面异步探活并拉起后台。静默或带临时参数启动时由此处启动宿主。
/// </summary>
public static class Program
{
    private const string BringToFrontEventName = @"Local\EzWinCommand.Desktop.BringToFront.Event";

    [STAThread]
    public static async Task Main(string[] args)
    {
        bool isBackground = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var hostArgsList = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (a.Equals("--host", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--host=", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--port", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
            {
                hostArgsList.Add(a);
                if ((string.Equals(a, "--host", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase)) &&
                    i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                {
                    hostArgsList.Add(args[++i]);
                }
            }
        }

        if (isBackground || hostArgsList.Count != 0)
        {
            var hostExe = FindHostExecutable();
            if (hostExe != null && File.Exists(hostExe))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = hostExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(hostExe)
                };
                foreach (var arg in hostArgsList) psi.ArgumentList.Add(arg);
                using var process = Process.Start(psi);
                // 有临时端口时，等到本次实例公布监听地址再打开桌面，避免桌面抢先启动默认端口。
                if (!isBackground && process != null)
                {
                    var endpoint = Path.Combine(InstallationPaths.Data(null, null), "runtime", "host-endpoint.json");
                    var sw = Stopwatch.StartNew();
                    while (!process.HasExited && !File.Exists(endpoint) && sw.Elapsed < TimeSpan.FromSeconds(10))
                        await Task.Delay(100);
                }
            }
        }

        // 登录自启动不打开管理窗口。
        if (isBackground)
        {
            return;
        }

        // 优先唤醒当前用户会话内已打开的窗口。
        try
        {
            using var evt = EventWaitHandle.OpenExisting(BringToFrontEventName);
            evt.Set();
            return;
        }
        catch
        {
            // 桌面端未运行，启动新进程
        }

        var desktopExe = FindDesktopExecutable();
        if (desktopExe != null && File.Exists(desktopExe))
        {
            var psi = new ProcessStartInfo
            {
                FileName = desktopExe,
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(desktopExe)
            };
            Process.Start(psi);
        }
    }

    private static string? FindHostExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "host", "EzWin.Host.exe"),
            Path.Combine(baseDir, "EzWin.Host.exe"),
            Path.Combine(baseDir, "..", "host", "EzWin.Host.exe"),
            Path.Combine(baseDir, "..", "EzWin.Host.exe")
        };

        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (File.Exists(full)) return full;
        }

        var devMatches = new List<string>();
        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            var devPaths = new[]
            {
                Path.Combine(dir.FullName, "artifacts", "publish", "host", "EzWin.Host.exe"),
                Path.Combine(dir.FullName, "artifacts", "publish", "EzWin.Host.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Host", "bin", "Release", "net8.0", "EzWin.Host.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Host", "bin", "Debug", "net8.0", "EzWin.Host.exe")
            };
            foreach (var p in devPaths)
            {
                if (File.Exists(p)) devMatches.Add(p);
            }
            dir = dir.Parent;
        }

        return devMatches
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string? FindDesktopExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "desktop", "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "..", "desktop", "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "..", "EzWin.Desktop.exe")
        };

        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (File.Exists(full)) return full;
        }

        var devMatches = new List<string>();
        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            var devPaths = new[]
            {
                Path.Combine(dir.FullName, "artifacts", "publish", "desktop", "EzWin.Desktop.exe"),
                Path.Combine(dir.FullName, "artifacts", "publish", "EzWin.Desktop.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Release", "net8.0-windows10.0.19041.0", "win-x64", "EzWin.Desktop.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Release", "net8.0-windows10.0.19041.0", "EzWin.Desktop.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64", "EzWin.Desktop.exe"),
                Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "EzWin.Desktop.exe")
            };
            foreach (var p in devPaths)
            {
                if (File.Exists(p)) devMatches.Add(p);
            }
            dir = dir.Parent;
        }

        return devMatches
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }
}
