using System.Diagnostics;
using EzWin.Protocol;
using Microsoft.Win32;

namespace EzWin.Host.Hosting;

public interface IRegistryAccessor
{
    string? GetValue(string subKey, string valueName);
    void SetValue(string subKey, string valueName, string value);
    void DeleteValue(string subKey, string valueName);
    bool ValueExists(string subKey, string valueName);
}

public class WindowsRegistryAccessor : IRegistryAccessor
{
    public string? GetValue(string subKey, string valueName)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public void SetValue(string subKey, string valueName, string value)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
        key?.SetValue(valueName, value);
    }

    public void DeleteValue(string subKey, string valueName)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public bool ValueExists(string subKey, string valueName)
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
        return key?.GetValue(valueName) != null;
    }
}

public interface IStartupRegistrationService
{
    StartupStatusDto GetStatus();
    StartupStatusDto SetStartup(bool enabled, string? customExecutablePath = null);
}

public class StartupRegistrationService : IStartupRegistrationService
{
    public const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "EzWinCommand";
    private static readonly string[] LegacyValueNames = { "EzWinCommandHost", "EzWinCommand-server" };

    private readonly IRegistryAccessor _registry;

    public StartupRegistrationService(IRegistryAccessor? registry = null)
    {
        _registry = registry ?? new WindowsRegistryAccessor();
    }

    public StartupStatusDto GetStatus()
    {
        var path = _registry.GetValue(RunSubKey, DefaultValueName);
        return new StartupStatusDto
        {
            IsEnabled = !string.IsNullOrWhiteSpace(path),
            ExecutablePath = path
        };
    }

    public StartupStatusDto SetStartup(bool enabled, string? customExecutablePath = null)
    {
        // Always clean up legacy startup names first (SYS-11)
        foreach (var legacy in LegacyValueNames)
        {
            if (_registry.ValueExists(RunSubKey, legacy))
            {
                _registry.DeleteValue(RunSubKey, legacy);
            }
        }

        if (enabled)
        {
            var exePath = ResolveSafeExecutablePath(customExecutablePath);

            string formattedPath;
            if (exePath.StartsWith('\"'))
            {
                formattedPath = exePath;
            }
            else if (exePath.EndsWith("EzWinCommand.exe", StringComparison.OrdinalIgnoreCase))
            {
                formattedPath = $"\"{exePath}\" --background";
            }
            else
            {
                formattedPath = $"\"{exePath}\"";
            }
            _registry.SetValue(RunSubKey, DefaultValueName, formattedPath);

            return new StartupStatusDto
            {
                IsEnabled = true,
                ExecutablePath = formattedPath
            };
        }
        else
        {
            _registry.DeleteValue(RunSubKey, DefaultValueName);
            return new StartupStatusDto
            {
                IsEnabled = false,
                ExecutablePath = null
            };
        }
    }

    public static string ResolveSafeExecutablePath(string? customExecutablePath = null)
    {
        var exePath = customExecutablePath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        }

        var fileName = !string.IsNullOrWhiteSpace(exePath) ? Path.GetFileName(exePath) : string.Empty;
        var isRawDotnetOrTestHost = string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(fileName, "testhost.exe", StringComparison.OrdinalIgnoreCase) ||
                                    fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(exePath) || isRawDotnetOrTestHost)
        {
            var baseDir = AppContext.BaseDirectory;
            var candidateLauncher = Path.Combine(baseDir, "EzWinCommand.exe");
            if (File.Exists(candidateLauncher)) return candidateLauncher;

            var candidateHost = Path.Combine(baseDir, "EzWin.Host.exe");
            if (File.Exists(candidateHost)) return candidateHost;
            var dir = new DirectoryInfo(baseDir);
            while (dir != null)
            {
                var l0 = Path.Combine(dir.FullName, "artifacts", "publish", "EzWinCommand.exe");
                if (File.Exists(l0)) return l0;

                var l1 = Path.Combine(dir.FullName, "src", "EzWin.Launcher", "bin", "Debug", "net8.0-windows", "EzWinCommand.exe");
                if (File.Exists(l1)) return l1;

                var p0 = Path.Combine(dir.FullName, "artifacts", "publish", "EzWin.Host.exe");
                if (File.Exists(p0)) return p0;

                var p1 = Path.Combine(dir.FullName, "artifacts", "publish", "host", "EzWin.Host.exe");
                if (File.Exists(p1)) return p1;

                var p2 = Path.Combine(dir.FullName, "src", "EzWin.Host", "bin", "Debug", "net8.0", "EzWin.Host.exe");
                if (File.Exists(p2)) return p2;

                dir = dir.Parent;
            }
            return Path.Combine(baseDir, "EzWin.Host.exe");
        }

        return exePath;
    }
}
