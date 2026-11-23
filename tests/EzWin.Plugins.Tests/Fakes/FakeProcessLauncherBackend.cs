using EzWin.Plugin.ApplicationLauncher.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeProcessLauncherBackend : IProcessLauncherBackend
{
    public Dictionary<string, (bool Valid, string? Path, string? Error)> UriHandlers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string ExecutablePath, string? Arguments)> LaunchedExecutables { get; } = new();
    public List<string> OpenedUris { get; } = new();
    public HashSet<string> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> TerminatedProcesses { get; } = new();

    public Func<string, string?, ProcessLaunchResult>? LaunchExecutableHandler { get; set; }
    public Func<string, ProcessLaunchResult>? OpenUriHandler { get; set; }
    public bool WaitForProcessReturnValue { get; set; } = true;

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath)
    {
        return ValidateUriHandler(uriScheme, out resolvedExecutablePath, out _);
    }

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath, out string? errorMessage)
    {
        if (UriHandlers.TryGetValue(uriScheme, out var handler))
        {
            resolvedExecutablePath = handler.Path;
            errorMessage = handler.Error;
            return handler.Valid;
        }

        resolvedExecutablePath = @"C:\Mock\" + uriScheme + ".exe";
        errorMessage = null;
        return true;
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        LaunchedExecutables.Add((executablePath, arguments));
        if (LaunchExecutableHandler != null)
        {
            return LaunchExecutableHandler(executablePath, arguments);
        }
        return new ProcessLaunchResult(true, 1234);
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        OpenedUris.Add(uri);
        if (OpenUriHandler != null)
        {
            return OpenUriHandler(uri);
        }
        return new ProcessLaunchResult(true, 5678);
    }

    public bool IsProcessRunning(string processName)
    {
        return RunningProcesses.Contains(processName);
    }

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(WaitForProcessReturnValue);
    }

    public int TerminateProcessByName(string processName)
    {
        TerminatedProcesses.Add(processName);
        if (RunningProcesses.Remove(processName))
        {
            return 1;
        }
        return 1;
    }
}
