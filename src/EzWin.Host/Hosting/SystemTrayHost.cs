using EzWin.Host.State;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Host.Hosting;

public interface IDesktopProcessLauncher
{
    bool LaunchDesktopGui();
}

public class DefaultDesktopProcessLauncher : IDesktopProcessLauncher
{
    private readonly ILogger<DefaultDesktopProcessLauncher> _logger;

    public DefaultDesktopProcessLauncher(ILogger<DefaultDesktopProcessLauncher>? logger = null)
    {
        _logger = logger ?? NullLogger<DefaultDesktopProcessLauncher>.Instance;
    }

    public bool LaunchDesktopGui()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(@"Local\EzWinCommand.Desktop.BringToFront.Event");
                    evt.Set();
                    _logger.LogInformation("Sent BringToFront event to existing EzWin.Desktop instance.");
                    return true;
                }
                catch
                {
                    // 桌面端未运行，继续拉起新进程
                }
            }

            var desktopPath = FindDesktopExecutable();
            if (desktopPath == null)
            {
                _logger.LogWarning("EzWin.Desktop executable was not found.");
                return false;
            }

            _logger.LogInformation("Launching EzWin.Desktop from: {Path}", desktopPath);
            var psi = new ProcessStartInfo
            {
                FileName = desktopPath,
                WorkingDirectory = Path.GetDirectoryName(desktopPath) ?? AppContext.BaseDirectory,
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to launch EzWin.Desktop process.");
            return false;
        }
    }

    public static string? ResolveDesktopExecutablePath(string? baseDirectory = null)
    {
        var baseDir = baseDirectory ?? AppContext.BaseDirectory;

        // 1. Check relative release topology and local outputs
        var pathsToCheck = new[]
        {
            Path.Combine(baseDir, "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "net8.0-windows10.0.19041.0", "win-x64", "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "net8.0-windows10.0.19041.0", "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "..", "desktop", "EzWin.Desktop.exe"),
            Path.Combine(baseDir, "desktop", "EzWin.Desktop.exe"),
        };

        foreach (var p in pathsToCheck)
        {
            var full = Path.GetFullPath(p);
            if (File.Exists(full))
            {
                return full;
            }
        }

        // 2. Check development directories (prefer net8.0-windows10.0.19041.0\win-x64 WinUI 3 build)
        var current = new DirectoryInfo(baseDir);
        while (current != null)
        {
            var devCandidates = new[]
            {
                Path.Combine(current.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64", "EzWin.Desktop.exe"),
                Path.Combine(current.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "EzWin.Desktop.exe"),
                Path.Combine(current.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows", "EzWin.Desktop.exe"),
                Path.Combine(current.FullName, "artifacts", "publish", "desktop", "EzWin.Desktop.exe"),
                Path.Combine(current.FullName, "artifacts", "publish", "EzWin.Desktop.exe"),
            };

            foreach (var cand in devCandidates)
            {
                if (File.Exists(cand))
                {
                    return cand;
                }
            }

            current = current.Parent;
        }

        return null;
    }

    private static string? FindDesktopExecutable() => ResolveDesktopExecutablePath();
}

public interface ISystemTrayHost : IDisposable
{
    bool IsInitialized { get; }
    void OpenDesktopGui();
    void OpenDesktopManagement();
    void RequestExit();
    void RequestShutdown();
    void RestartHost();
}

public class SystemTrayHost : ISystemTrayHost, IHostedService
{
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IDesktopProcessLauncher _desktopLauncher;
    private readonly IHostRestartCoordinator? _restartCoordinator;
    private readonly IStateHub? _stateHub;
    private readonly ILogger<SystemTrayHost> _logger;
    private readonly bool _enableNativeTray;
    private readonly WndProcDelegate _wndProcDelegate;

    private bool _isInitialized;
    private bool _disposed;
    private Thread? _trayThread;
    private CancellationTokenSource? _cts;
    private IntPtr _hWnd = IntPtr.Zero;
    private bool _trayCreated;
    private NOTIFYICONDATAW _nid;

    public bool IsInitialized => _isInitialized;

    public SystemTrayHost(
        IHostApplicationLifetime lifetime,
        IDesktopProcessLauncher? desktopLauncher = null,
        ILogger<SystemTrayHost>? logger = null,
        bool enableNativeTray = true)
        : this(lifetime, desktopLauncher, null, null, logger, enableNativeTray)
    {
    }

    public SystemTrayHost(
        IHostApplicationLifetime lifetime,
        IDesktopProcessLauncher? desktopLauncher,
        IHostRestartCoordinator? restartCoordinator,
        IStateHub? stateHub,
        ILogger<SystemTrayHost>? logger = null,
        bool enableNativeTray = true)
    {
        _lifetime = lifetime;
        _desktopLauncher = desktopLauncher ?? new DefaultDesktopProcessLauncher();
        _restartCoordinator = restartCoordinator;
        _stateHub = stateHub;
        _logger = logger ?? NullLogger<SystemTrayHost>.Instance;
        _enableNativeTray = enableNativeTray;
        _wndProcDelegate = TrayWndProc;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_enableNativeTray || !OperatingSystem.IsWindows())
        {
            _logger.LogInformation("SystemTrayHost native tray disabled or not running on Windows.");
            return Task.CompletedTask;
        }

        try
        {
            _cts = new CancellationTokenSource();
            _trayThread = new Thread(RunTrayMessageLoop)
            {
                IsBackground = true,
                Name = "EzWinCommand.SystemTray"
            };
            _trayThread.SetApartmentState(ApartmentState.STA);
            _trayThread.Start();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to initialize SystemTrayHost. Safely degrading without system tray.");
            _isInitialized = false;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void OpenDesktopGui()
    {
        _logger.LogInformation("Opening EzWin.Desktop GUI on demand.");
        _desktopLauncher.LaunchDesktopGui();
    }

    public void OpenDesktopManagement()
    {
        OpenDesktopGui();
    }

    public static string? ResolveDesktopExecutablePath(string? baseDirectory = null) =>
        DefaultDesktopProcessLauncher.ResolveDesktopExecutablePath(baseDirectory);

    public void RequestExit()
    {
        _logger.LogInformation("System tray requested platform exit. Initiating graceful shutdown.");
        try
        {
            _stateHub?.BroadcastEvent("host.shutting_down", new { reason = "System tray requested platform exit." }, loopbackOnly: true);
            // 稍作等待，让 SSE 广播事件完整推送至桌面端，使其主动停止重连并开始优雅关闭
            Thread.Sleep(250);
        }
        catch { }

        try
        {
            CloseRunningDesktopProcesses();
        }
        catch { }

        _lifetime.StopApplication();
    }

    public void RequestShutdown()
    {
        RequestExit();
    }

    public void RestartHost()
    {
        _logger.LogInformation("System tray requested host restart.");
        _restartCoordinator?.ScheduleRestart("Manual restart via system tray");
    }

    private static void CloseRunningDesktopProcesses()
    {
        try
        {
            var desktopProcesses = Process.GetProcessesByName("EzWin.Desktop");
            foreach (var p in desktopProcesses)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(1000))
                        {
                            p.Kill();
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private void RunTrayMessageLoop()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            if (!Environment.UserInteractive)
            {
                _logger.LogWarning("System is running in non-interactive session. Safely degrading system tray.");
                _isInitialized = false;
                return;
            }

            var className = $"EzWinCommand_TrayWindowClass_{Guid.NewGuid():N}";
            var hInstance = GetModuleHandleW(null);

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                style = 0,
                lpfnWndProc = _wndProcDelegate,
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = hInstance,
                hIcon = LoadIconW(IntPtr.Zero, IDI_APPLICATION),
                hCursor = IntPtr.Zero,
                hbrBackground = IntPtr.Zero,
                lpszMenuName = null,
                lpszClassName = className,
                hIconSm = IntPtr.Zero
            };

            if (RegisterClassExW(ref wc) == 0)
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogWarning("RegisterClassExW failed with error code {Error}. Safely degrading system tray.", err);
                _isInitialized = false;
                return;
            }

            _hWnd = CreateWindowExW(
                0,
                className,
                "EzWinCommandTrayHostWindow",
                0,
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            if (_hWnd == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogWarning("CreateWindowExW failed with error code {Error}. Safely degrading system tray.", err);
                _isInitialized = false;
                return;
            }

            _nid = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hWnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAYICON,
                hIcon = LoadIconW(IntPtr.Zero, IDI_APPLICATION),
                szTip = "EzWinCommand 后台服务",
                szInfo = string.Empty,
                szInfoTitle = string.Empty
            };

            if (!Shell_NotifyIconW(NIM_ADD, ref _nid))
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogWarning("Shell_NotifyIconW NIM_ADD failed with error code {Error}. Safely degrading system tray.", err);
                DestroyWindow(_hWnd);
                _hWnd = IntPtr.Zero;
                _isInitialized = false;
                return;
            }

            _trayCreated = true;
            _isInitialized = true;
            _logger.LogInformation("System tray host successfully initialized.");

            while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error occurred in system tray loop. Safely degrading.");
            _isInitialized = false;
        }
        finally
        {
            CleanupTray();
            _isInitialized = false;
        }
    }

    private IntPtr TrayWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TRAYICON:
                var mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouseMsg == WM_RBUTTONUP || mouseMsg == WM_CONTEXTMENU)
                {
                    ShowContextMenu(hWnd);
                    return IntPtr.Zero;
                }
                if (mouseMsg == WM_LBUTTONDBLCLK)
                {
                    OpenDesktopManagement();
                    return IntPtr.Zero;
                }
                break;

            case WM_COMMAND:
                var cmdId = (uint)(wParam.ToInt64() & 0xFFFF);
                if (cmdId == CMD_OPEN_MANAGEMENT)
                {
                    OpenDesktopManagement();
                    return IntPtr.Zero;
                }
                if (cmdId == CMD_RESTART)
                {
                    RestartHost();
                    return IntPtr.Zero;
                }
                if (cmdId == CMD_EXIT)
                {
                    RequestShutdown();
                    return IntPtr.Zero;
                }
                break;

            case WM_CLOSE:
                CleanupTray();
                PostQuitMessage(0);
                return IntPtr.Zero;

            case WM_DESTROY:
                CleanupTray();
                PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu(IntPtr hWnd)
    {
        if (!OperatingSystem.IsWindows()) return;

        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(hMenu, MF_STRING, (IntPtr)CMD_OPEN_MANAGEMENT, "打开管理界面");
            AppendMenuW(hMenu, MF_STRING, (IntPtr)CMD_RESTART, "重启后台服务");
            AppendMenuW(hMenu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
            AppendMenuW(hMenu, MF_STRING, (IntPtr)CMD_EXIT, "退出 EzWinCommand");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(hWnd);
            TrackPopupMenuEx(hMenu, TPM_RIGHTBUTTON, pt.x, pt.y, hWnd, IntPtr.Zero);
            PostMessageW(hWnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to display tray context menu.");
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    private void CleanupTray()
    {
        if (!OperatingSystem.IsWindows()) return;

        if (_trayCreated)
        {
            _trayCreated = false;
            try
            {
                Shell_NotifyIconW(NIM_DELETE, ref _nid);
            }
            catch { }
        }

        var hwnd = Interlocked.Exchange(ref _hWnd, IntPtr.Zero);
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                DestroyWindow(hwnd);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _cts?.Cancel();
        }
        catch { }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var hwnd = _hWnd;
                if (hwnd != IntPtr.Zero)
                {
                    PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch { }
        }

        try
        {
            if (_trayThread != null && _trayThread.IsAlive)
            {
                _trayThread.Join(1500);
            }
        }
        catch { }

        _isInitialized = false;
        GC.SuppressFinalize(this);
    }

    #region Win32 P/Invoke Interop

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_DELETE = 0x00000002;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private static readonly IntPtr IDI_APPLICATION = (IntPtr)32512;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const uint WM_NULL = 0x0000;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_TRAYICON = 0x8000 + 100;

    private const int CMD_OPEN_MANAGEMENT = 1001;
    private const int CMD_RESTART = 1002;
    private const int CMD_EXIT = 1003;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lpTPMParams);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    #endregion
}
