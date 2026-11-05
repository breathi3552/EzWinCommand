using EzWin.Plugin.ApplicationLauncher.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeProcessLauncherBackend : IProcessLauncherBackend
{
    public HashSet<string> ValidUriSchemes { get; } = new(StringComparer.OrdinalIgnoreCase) { "yy", "steam" };
    public Dictionary<string, string> SchemeToExecutableMap { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yy"] = @"C:\Program Files\YY\YY.exe",
        ["steam"] = @"C:\Program Files (x86)\Steam\steam.exe"
    };

    public HashSet<string> ExistingExecutables { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Program Files (x86)\Steam\steam.exe",
        @"C:\Program Files\YY\YY.exe",
        @"C:\Windows\notepad.exe",
        Path.Combine(Environment.SystemDirectory, "notepad.exe"),
        Path.Combine(Environment.SystemDirectory, "calc.exe")
    };

    public HashSet<string> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string ExecutablePath, string? Arguments)> ExecutableLaunches { get; } = new();
    public List<string> OpenedUris { get; } = new();
    public List<string> TerminatedProcesses { get; } = new();

    public bool ShouldFailWaitForProcess { get; set; }
    public int TerminateCountToReturn { get; set; } = 1;

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath)
    {
        if (ValidUriSchemes.Contains(uriScheme))
        {
            SchemeToExecutableMap.TryGetValue(uriScheme, out resolvedExecutablePath);
            return true;
        }

        resolvedExecutablePath = null;
        return false;
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        if (!ExistingExecutables.Contains(executablePath))
        {
            return new ProcessLaunchResult(false, Error: $"Executable not found: {executablePath}");
        }

        ExecutableLaunches.Add((executablePath, arguments));
        return new ProcessLaunchResult(true, ProcessId: 1234);
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        var colonIdx = uri.IndexOf(':');
        if (colonIdx <= 0)
        {
            return new ProcessLaunchResult(false, Error: "Malformed URI");
        }

        var scheme = uri.Substring(0, colonIdx);
        if (!ValidateUriHandler(scheme, out _))
        {
            return new ProcessLaunchResult(false, Error: $"No handler for URI scheme: {scheme}");
        }

        OpenedUris.Add(uri);
        return new ProcessLaunchResult(true, ProcessId: 5678);
    }

    public bool IsProcessRunning(string processName)
    {
        var cleanName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
        return RunningProcesses.Contains(cleanName);
    }

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (ShouldFailWaitForProcess)
        {
            return Task.FromResult(false);
        }

        var cleanName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
        RunningProcesses.Add(cleanName);
        return Task.FromResult(true);
    }

    public int TerminateProcessByName(string processName)
    {
        var cleanName = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;

        TerminatedProcesses.Add(cleanName);
        RunningProcesses.Remove(cleanName);
        return TerminateCountToReturn;
    }
}
