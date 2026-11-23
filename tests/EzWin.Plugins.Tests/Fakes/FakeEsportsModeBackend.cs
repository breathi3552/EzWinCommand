using EzWin.Plugin.EsportsMode.Internal;

namespace EzWin.Plugins.Tests.Fakes;

public class FakeEsportsModeBackend : IEsportsModeBackend
{
    public string? DetectedSteamPath { get; set; } = @"C:\Program Files (x86)\Steam\steam.exe";
    public bool ValidateYyUriHandlerResult { get; set; } = true;
    public string? ResolvedYyPath { get; set; } = @"C:\Program Files (x86)\YY\YY.exe";
    public string? ValidateYyErrorMessage { get; set; }

    public List<string> OpenedUris { get; } = new();
    public List<(string ExecutablePath, string? Arguments, string? WorkingDirectory)> LaunchedProcesses { get; } = new();
    public HashSet<string> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> TerminatedProcessNames { get; } = new();

    public bool OpenUriResult { get; set; } = true;
    public bool LaunchProcessResult { get; set; } = true;
    public bool WaitForProcessResult { get; set; } = true;

    public string? DetectSteamPath() => DetectedSteamPath;

    public bool ValidateYyUriHandler(out string? resolvedPath, out string? errorMessage)
    {
        resolvedPath = ResolvedYyPath;
        errorMessage = ValidateYyErrorMessage;
        return ValidateYyUriHandlerResult;
    }

    public bool OpenUri(string uri)
    {
        OpenedUris.Add(uri);
        return OpenUriResult;
    }

    public bool LaunchProcess(string executablePath, string? arguments = null, string? workingDirectory = null)
    {
        LaunchedProcesses.Add((executablePath, arguments, workingDirectory));
        return LaunchProcessResult;
    }

    public bool IsProcessRunning(string processName)
    {
        return RunningProcesses.Contains(processName);
    }

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(WaitForProcessResult);
    }

    public int TerminateProcessesByName(string processName)
    {
        TerminatedProcessNames.Add(processName);
        if (RunningProcesses.Remove(processName))
        {
            return 1;
        }
        return 1;
    }
}
