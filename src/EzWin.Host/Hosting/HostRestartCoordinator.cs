using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Hosting;

public class HostRestartCoordinator : IHostRestartCoordinator
{
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<HostRestartCoordinator> _logger;
    private readonly bool _enableProcessSpawn;
    private readonly object _lock = new();

    private bool _isRestartScheduled;
    private string? _lastRestartReason;
    private int _restartCount;

    public bool IsRestartScheduled
    {
        get { lock (_lock) return _isRestartScheduled; }
    }

    public string? LastRestartReason
    {
        get { lock (_lock) return _lastRestartReason; }
    }

    public int RestartCount
    {
        get { lock (_lock) return _restartCount; }
    }

    public HostRestartCoordinator(
        IHostApplicationLifetime lifetime,
        IConfiguration configuration,
        ILogger<HostRestartCoordinator> logger)
    {
        _lifetime = lifetime;
        _logger = logger;
        _enableProcessSpawn = configuration.GetValue<bool?>("Hosting:EnableProcessRestart")
            ?? string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "EzWin.Host", StringComparison.OrdinalIgnoreCase);
    }

    public void ScheduleRestart(string reason, TimeSpan? delay = null)
    {
        lock (_lock)
        {
            _restartCount++;
            _lastRestartReason = reason;

            if (_isRestartScheduled)
            {
                _logger.LogInformation("Host restart already scheduled; updated reason: {Reason}", reason);
                return;
            }

            _isRestartScheduled = true;
            _logger.LogInformation("Scheduling host restart: {Reason} (spawn enabled: {SpawnEnabled})", reason, _enableProcessSpawn);

            if (_enableProcessSpawn)
            {
                var restartDelay = delay ?? TimeSpan.FromMilliseconds(300);
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(restartDelay);
                        var processPath = Environment.ProcessPath;
                        var isHostExe = !string.IsNullOrEmpty(processPath) &&
                            string.Equals(Path.GetFileNameWithoutExtension(processPath), "EzWin.Host", StringComparison.OrdinalIgnoreCase);

                        if (isHostExe && File.Exists(processPath!))
                        {
                            var psi = new ProcessStartInfo
                            {
                                FileName = processPath!,
                                WorkingDirectory = Path.GetDirectoryName(processPath) ?? AppContext.BaseDirectory,
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
                            {
                                if (!string.Equals(arg, "--wait-restart", StringComparison.OrdinalIgnoreCase))
                                    psi.ArgumentList.Add(arg);
                            }
                            psi.ArgumentList.Add("--wait-restart");
                            Process.Start(psi);
                        }
                        _lifetime.StopApplication();
                    }
                    catch (Exception ex)
                    {
                        lock (_lock) _isRestartScheduled = false;
                        _logger.LogError(ex, "Failed to spawn new host process during restart");
                    }
                });
            }
        }
    }
}
