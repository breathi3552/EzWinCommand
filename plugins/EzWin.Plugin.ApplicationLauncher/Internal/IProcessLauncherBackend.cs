namespace EzWin.Plugin.ApplicationLauncher.Internal;

public record ProcessLaunchResult(bool Success, int? ProcessId = null, string? Error = null);
public record ProcessTerminationResult(int Count, string? Error = null);

public interface IProcessLauncherBackend
{
    bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath, out string? errorMessage);
    ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null);
    ProcessLaunchResult OpenUri(string uri);
    bool IsProcessRunning(string processName);
    Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default);
    Task<ProcessTerminationResult> TerminateProcessByNameAsync(string processName, CancellationToken cancellationToken);
}
