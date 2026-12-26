using EzWin.Plugin.ApplicationLauncher.Internal;

namespace EzWin.Plugins.Tests.Fakes;

internal sealed class FakeProcessLauncherBackend(List<WindowsRequest>? requests = null) : IProcessLauncherBackend
{
    public List<WindowsRequest> Requests { get; } = requests ?? [];
    public Dictionary<string, string> UriHandlers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ProcessTerminationResult> FailedTerminations { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool AcceptExecutableLaunch { get; set; } = true;

    public bool ValidateUriHandler(string uriScheme, out string? resolvedExecutablePath, out string? errorMessage)
    {
        errorMessage = null;
        return UriHandlers.TryGetValue(uriScheme, out resolvedExecutablePath);
    }

    public ProcessLaunchResult LaunchExecutable(string executablePath, string? arguments = null)
    {
        Requests.Add(new LaunchRequest(executablePath, arguments));
        return AcceptExecutableLaunch ? new(true) : new(false, Error: "Executable unavailable");
    }

    public ProcessLaunchResult OpenUri(string uri)
    {
        Requests.Add(new OpenUriRequest(uri));
        return new(true);
    }

    public bool IsProcessRunning(string processName) => RunningProcesses.ContainsKey(processName);

    public Task<bool> WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(new WaitForProcessRequest(processName, timeout));
        return Task.FromResult(IsProcessRunning(processName));
    }

    public Task<ProcessTerminationResult> TerminateProcessByNameAsync(string processName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(new TerminateRequest(processName));
        if (FailedTerminations.TryGetValue(processName, out var failure))
        {
            RunningProcesses[processName] -= failure.Count;
            return Task.FromResult(failure);
        }
        RunningProcesses.Remove(processName, out var count);
        return Task.FromResult(new ProcessTerminationResult(count));
    }
}
