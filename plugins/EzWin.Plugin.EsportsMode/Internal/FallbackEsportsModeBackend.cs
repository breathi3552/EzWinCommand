namespace EzWin.Plugin.EsportsMode.Internal;

public class FallbackEsportsModeBackend : IEsportsModeBackend
{
    public string? MockSteamPath { get; set; }
    public bool MockYyHandlerValid { get; set; } = true;
    public string? MockYyExecutablePath { get; set; } = @"C:\Program Files (x86)\YY\YY.exe";
    public HashSet<string> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> OpenedUris { get; } = new();
    public List<(string ExecutablePath, string? Arguments, string? WorkingDirectory)> LaunchedProcesses { get; } = new();

    public string? DetectSteamPath()
    {
        return MockSteamPath;
    }

    public bool ValidateYyUriHandler(out string? resolvedPath, out string? errorMessage)
    {
        resolvedPath = MockYyExecutablePath;
        if (!MockYyHandlerValid)
        {
            errorMessage = "系统未注册 'yy' 协议或关联文件不存在。";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public bool OpenUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        OpenedUris.Add(uri);
        return true;
    }

    public bool LaunchProcess(string executablePath, string? arguments = null, string? workingDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        LaunchedProcesses.Add((executablePath, arguments, workingDirectory));
        var fileName = Path.GetFileNameWithoutExtension(executablePath);
        RunningProcesses.Add(fileName);
        return true;
    }

    public bool IsProcessRunning(string processName)
    {
        return RunningProcesses.Contains(processName);
    }

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(RunningProcesses.Contains(processName));
    }

    public int TerminateProcessesByName(string processName)
    {
        if (RunningProcesses.Remove(processName))
        {
            return 1;
        }
        return 0;
    }
}
