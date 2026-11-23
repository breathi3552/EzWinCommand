namespace EzWin.Plugin.EsportsMode.Internal;

public interface IEsportsModeBackend
{
    string? DetectSteamPath();
    bool ValidateYyUriHandler(out string? resolvedPath, out string? errorMessage);
    bool OpenUri(string uri);
    bool LaunchProcess(string executablePath, string? arguments = null, string? workingDirectory = null);
    bool IsProcessRunning(string processName);
    Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default);
    int TerminateProcessesByName(string processName);
}
