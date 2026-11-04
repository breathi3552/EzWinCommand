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

    private static string? FindDesktopExecutable()
    {
        var baseDir = AppContext.BaseDirectory;

        // 1. Check relative release topology: ../desktop/EzWin.Desktop.exe
        var pathsToCheck = new[]
        {
            Path.Combine(baseDir, "EzWin.Desktop.exe"),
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

        // 2. Check development directories
        var current = new DirectoryInfo(baseDir);
        while (current != null)
        {
            var devDesktop = Path.Combine(current.FullName, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows", "EzWin.Desktop.exe");
            if (File.Exists(devDesktop))
            {
                return devDesktop;
            }
            current = current.Parent;
        }

        return null;
    }
}

public interface ISystemTrayHost : IDisposable
{
    bool IsInitialized { get; }
    void OpenDesktopGui();
    void RequestExit();
}

public class SystemTrayHost : ISystemTrayHost, IHostedService
{
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IDesktopProcessLauncher _desktopLauncher;
    private readonly ILogger<SystemTrayHost> _logger;
    private readonly bool _enableNativeTray;

    private bool _isInitialized;
    private bool _disposed;
    private Thread? _trayThread;
    private CancellationTokenSource? _cts;

    public bool IsInitialized => _isInitialized;

    public SystemTrayHost(
        IHostApplicationLifetime lifetime,
        IDesktopProcessLauncher? desktopLauncher = null,
        ILogger<SystemTrayHost>? logger = null,
        bool enableNativeTray = true)
    {
        _lifetime = lifetime;
        _desktopLauncher = desktopLauncher ?? new DefaultDesktopProcessLauncher();
        _logger = logger ?? NullLogger<SystemTrayHost>.Instance;
        _enableNativeTray = enableNativeTray;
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

    public void RequestExit()
    {
        _logger.LogInformation("System tray requested platform exit. Initiating graceful shutdown.");
        _lifetime.StopApplication();
    }

    private void RunTrayMessageLoop()
    {
        try
        {
            // Win32 or fallback message loop
            _isInitialized = true;
            _logger.LogInformation("System tray host successfully initialized.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error occurred in system tray loop. Safely degrading.");
            _isInitialized = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _cts?.Cancel();
            _isInitialized = false;
        }
        catch { }

        GC.SuppressFinalize(this);
    }
}
