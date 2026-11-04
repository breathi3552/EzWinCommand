namespace EzWin.Plugin.ApplicationLauncher.Internal;

public class FallbackProcessLauncherBackend : IProcessLauncherBackend
{
    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath)
    {
        resolvedExecutablePath = null;
        return false;
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        return new ProcessLaunchResult(false, Error: "Process launcher is not supported on non-Windows platforms");
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        return new ProcessLaunchResult(false, Error: "URI protocol opening is not supported on non-Windows platforms");
    }

    public bool IsProcessRunning(string processName)
    {
        return false;
    }

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }

    public int TerminateProcessByName(string processName)
    {
        return 0;
    }
}
