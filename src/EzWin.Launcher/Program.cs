using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace EzWin.Launcher;

/// <summary>
/// EzWinCommand 顶层统一启动器入口点（编译产物 EzWinCommand.exe）。
/// 架构设计说明：
/// 1. 检查后台 EzWin.Host 是否已在线；若未运行，后台静默拉起 EzWin.Host.exe（透传 --host / --port 等参数）。
/// 2. 若命令行含 --background（供 Windows 登录自启动使用），在宿主启动后直接退出。
/// 3. 若命令行不含 --background，在宿主就绪后拉起 EzWin.Desktop.exe（若已运行则信号唤醒前置还原）。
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

            if (a.StartsWith("--host", StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith("--port", StringComparison.OrdinalIgnoreCase))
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

        var hostArgs = string.Join(" ", hostArgsList);

        // 1. 解析目标宿主地址
        var baseAddress = ResolveHostBaseAddress();

        // 2. 检查宿主是否在线
        bool isOnline = await IsHostOnlineAsync(baseAddress);
        if (!isOnline)
        {
            var hostExe = FindHostExecutable();
            if (hostExe != null && File.Exists(hostExe))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = hostExe,
                    Arguments = hostArgs,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(hostExe)
                };
                Process.Start(psi);

                // 轮询探活直到宿主就绪（最多等待 15 秒）
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed < TimeSpan.FromSeconds(15))
                {
                    await Task.Delay(150);
                    baseAddress = ResolveHostBaseAddress();
                    if (await IsHostOnlineAsync(baseAddress))
                    {
                        isOnline = true;
                        break;
                    }
                }
            }
        }

        // 3. 静默后台模式直接退出
        if (isBackground)
        {
            return;
        }

        // 4. GUI 模式：尝试唤醒已有实例或拉起 EzWin.Desktop.exe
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

    private static async Task<bool> IsHostOnlineAsync(string baseAddress)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
            var url = $"{baseAddress.TrimEnd('/')}/ping";
            var response = await client.GetAsync(url);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveHostBaseAddress()
    {
        var envUrl = Environment.GetEnvironmentVariable("EZWIN_HOST_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            return envUrl.Trim().TrimEnd('/');
        }

        var envPort = Environment.GetEnvironmentVariable("EZWIN_PORT");
        if (!string.IsNullOrWhiteSpace(envPort) && int.TryParse(envPort, out var p) && p is >= 1 and <= 65535)
        {
            return $"http://127.0.0.1:{p}";
        }
        var endpointFile = ResolveHostEndpointFilePath();
        if (File.Exists(endpointFile))
        {
            try
            {
                var json = File.ReadAllText(endpointFile);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("Port", out var portProp) ||
                    doc.RootElement.TryGetProperty("port", out portProp))
                {
                    if (portProp.TryGetInt32(out var filePort) && filePort is >= 1 and <= 65535)
                    {
                        return $"http://127.0.0.1:{filePort}";
                    }
                }
            }
            catch { }
        }
        var hostConfigFile = ResolveHostConfigFilePath();
        if (File.Exists(hostConfigFile))
        {
            try
            {
                var json = File.ReadAllText(hostConfigFile);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("port", out var portProp) ||
                    doc.RootElement.TryGetProperty("Port", out portProp))
                {
                    if (portProp.TryGetInt32(out var cfgPort) && cfgPort is >= 1 and <= 65535)
                    {
                        return $"http://127.0.0.1:{cfgPort}";
                    }
                }
            }
            catch { }
        }

        return "http://127.0.0.1:8080";
    }

    public static string ResolveDataDirectory(string? overrideDataDir = null, string? overrideBaseDir = null)
    {
        var envData = overrideDataDir ?? Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envData))
        {
            return envData;
        }

        var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
        if (IsPortableMode(baseDir))
        {
            return Path.Combine(baseDir, "data");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "EzWinCommand", "data");
    }

    public static string ResolveHostEndpointFilePath(string? overrideDataDir = null, string? overrideBaseDir = null)
    {
        return Path.Combine(ResolveDataDirectory(overrideDataDir, overrideBaseDir), "runtime", "host-endpoint.json");
    }

    public static string ResolveHostConfigFilePath(string? overrideDataDir = null, string? overrideBaseDir = null)
    {
        return Path.Combine(ResolveDataDirectory(overrideDataDir, overrideBaseDir), "config", "host.json");
    }

    public static string ResolvePluginsDirectory(string? overrideDataDir = null, string? overrideBaseDir = null)
    {
        var envData = overrideDataDir ?? Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envData))
        {
            return Path.Combine(envData, "plugins");
        }

        var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
        if (IsPortableMode(baseDir))
        {
            return Path.Combine(baseDir, "data", "plugins");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "EzWinCommand", "plugins");
    }

    public static bool IsPortableMode(string? overrideBaseDir = null)
    {
        var envData = Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envData))
        {
            return false;
        }

        var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDir, "portable.marker")))
        {
            return true;
        }

        var localData = Path.Combine(baseDir, "data");
        var normalized = baseDir.Replace('\\', '/');
        var isBin = normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase) || normalized.EndsWith("/bin", StringComparison.OrdinalIgnoreCase);
        return Directory.Exists(localData) && !isBin;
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

        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            var dev1 = Path.Combine(dir.FullName, "src", "EzWin.Host", "bin", "Debug", "net8.0", "EzWin.Host.exe");
            if (File.Exists(dev1)) return dev1;

            var pub1 = Path.Combine(dir.FullName, "artifacts", "publish", "host", "EzWin.Host.exe");
            if (File.Exists(pub1)) return pub1;
            var pub2 = Path.Combine(dir.FullName, "artifacts", "publish", "EzWin.Host.exe");
            if (File.Exists(pub2)) return pub2;

            dir = dir.Parent;
        }

        return null;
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

        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            var devWinUi = Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64", "EzWin.Desktop.exe");
            if (File.Exists(devWinUi)) return devWinUi;

            var devWinUi2 = Path.Combine(dir.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "EzWin.Desktop.exe");
            if (File.Exists(devWinUi2)) return devWinUi2;

            var pub1 = Path.Combine(dir.FullName, "artifacts", "publish", "desktop", "EzWin.Desktop.exe");
            if (File.Exists(pub1)) return pub1;

            var pub2 = Path.Combine(dir.FullName, "artifacts", "publish", "EzWin.Desktop.exe");
            if (File.Exists(pub2)) return pub2;
            dir = dir.Parent;
        }

        return null;
    }
}
