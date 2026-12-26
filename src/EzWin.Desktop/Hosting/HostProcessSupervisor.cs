using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Protocol;

namespace EzWin.Desktop.Hosting;

public interface IHostProbe
{
    Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default);
}

public class DefaultHostProbe : IHostProbe
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(1) };

    public async Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default)
    {
        try
        {
            var uri = new Uri(new Uri(baseAddress.TrimEnd('/') + "/"), "api/v3/identity");
            using var response = await HttpClient.GetAsync(uri, ct);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var identity = await response.Content.ReadFromJsonAsync<ServerIdentityResponse>(cancellationToken: ct);
            return identity?.ProtocolVersion == "v3" && Guid.TryParse(identity.ServerId, out _);
        }
        catch
        {
            return false;
        }
    }
}

public interface IHostProcessStarter
{
    bool StartHostProcess(string? customHostPath = null);
}

public class DefaultHostProcessStarter : IHostProcessStarter
{
    public bool StartHostProcess(string? customHostPath = null)
    {
        try
        {
            var hostExe = customHostPath ?? FindHostExecutable();
            if (hostExe == null || !File.Exists(hostExe))
            {
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = hostExe,
                WorkingDirectory = Path.GetDirectoryName(hostExe) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? FindHostExecutable()
    {
        var baseDir = AppContext.BaseDirectory;

        // 1. Check relative production layout: ../host/EzWin.Host.exe or host/EzWin.Host.exe
        var candidates = new[]
        {
            Path.Combine(baseDir, "EzWin.Host.exe"),
            Path.Combine(baseDir, "..", "host", "EzWin.Host.exe"),
            Path.Combine(baseDir, "host", "EzWin.Host.exe"),
        };

        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (File.Exists(full))
            {
                return full;
            }
        }

        // 2. 开发源码树下收集所有已构建宿主并取最新编译产物
        var devMatches = new List<string>();
        var current = new DirectoryInfo(baseDir);
        while (current != null)
        {
            var devCandidates = new[]
            {
                Path.Combine(current.FullName, "artifacts", "publish", "host", "EzWin.Host.exe"),
                Path.Combine(current.FullName, "src", "EzWin.Host", "bin", "Release", "net8.0", "EzWin.Host.exe"),
                Path.Combine(current.FullName, "src", "EzWin.Host", "bin", "Debug", "net8.0", "EzWin.Host.exe")
            };
            foreach (var cand in devCandidates)
            {
                if (File.Exists(cand)) devMatches.Add(cand);
            }
            current = current.Parent;
        }

        return devMatches
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }
}

public class HostProcessSupervisor
{
    private readonly IHostProbe _probe;
    private readonly IHostProcessStarter _starter;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _defaultTimeout;

    public HostProcessSupervisor(
        IHostProbe? probe = null,
        IHostProcessStarter? starter = null,
        TimeSpan? pollInterval = null,
        TimeSpan? defaultTimeout = null)
    {
        _probe = probe ?? new DefaultHostProbe();
        _starter = starter ?? new DefaultHostProcessStarter();
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(150);
        _defaultTimeout = defaultTimeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task EnsureHostRunningAsync(
        string? baseAddress = null,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var targetAddress = baseAddress ?? HostEndpointResolver.ResolveBaseAddress();
        // 1. Probe if host is already running
        if (await _probe.IsHostOnlineAsync(targetAddress, ct))
        {
            return;
        }

        // 2. Not running; start process silently in background
        ct.ThrowIfCancellationRequested();
        _starter.StartHostProcess();

        // 3. Poll until online or timeout
        var maxWait = timeout ?? _defaultTimeout;
        var stopwatch = Stopwatch.StartNew();

        while (stopwatch.Elapsed < maxWait)
        {
            ct.ThrowIfCancellationRequested();

            targetAddress = baseAddress ?? HostEndpointResolver.ResolveBaseAddress();
            if (await _probe.IsHostOnlineAsync(targetAddress, ct))
            {
                return;
            }

            await Task.Delay(_pollInterval, ct);
        }

        throw new TimeoutException($"Timed out waiting for EzWin.Host to become online at {targetAddress} after {maxWait.TotalSeconds:F1}s.");
    }
}
