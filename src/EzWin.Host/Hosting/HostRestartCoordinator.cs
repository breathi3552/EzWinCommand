using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Hosting;

public class HostRestartCoordinator : IHostRestartCoordinator
{
    private readonly IHostApplicationLifetime? _lifetime;
    private readonly ILogger<HostRestartCoordinator>? _logger;
    private readonly bool _enableProcessSpawn;
    private readonly Action<string>? _onRestartScheduled;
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

    public event Action<string>? RestartScheduled;

    [ActivatorUtilitiesConstructor]
    public HostRestartCoordinator(
        IHostApplicationLifetime lifetime,
        IConfiguration configuration,
        ILogger<HostRestartCoordinator> logger)
        : this(lifetime, configuration, logger, enableProcessSpawn: null, onRestartScheduled: null)
    {
    }

    public HostRestartCoordinator(
        IHostApplicationLifetime? lifetime = null,
        IConfiguration? configuration = null,
        ILogger<HostRestartCoordinator>? logger = null,
        bool? enableProcessSpawn = null,
        Action<string>? onRestartScheduled = null)
    {
        _lifetime = lifetime;
        _logger = logger;
        _onRestartScheduled = onRestartScheduled;

        if (enableProcessSpawn.HasValue)
        {
            _enableProcessSpawn = enableProcessSpawn.Value;
        }
        else
        {
            var configValue = configuration?.GetValue<bool?>("Hosting:EnableProcessRestart");
            if (configValue.HasValue)
            {
                _enableProcessSpawn = configValue.Value;
            }
            else
            {
                var isTest = Process.GetCurrentProcess().ProcessName.Contains("testhost", StringComparison.OrdinalIgnoreCase);
                var isEzWinHostProcess = !string.IsNullOrEmpty(Environment.ProcessPath) &&
                    string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "EzWin.Host", StringComparison.OrdinalIgnoreCase);
                _enableProcessSpawn = !isTest && isEzWinHostProcess;
            }
        }
    }

    public void ScheduleRestart(string reason, TimeSpan? delay = null)
    {
        lock (_lock)
        {
            _restartCount++;
            _lastRestartReason = reason;

            _onRestartScheduled?.Invoke(reason);
            RestartScheduled?.Invoke(reason);

            if (_isRestartScheduled)
            {
                _logger?.LogInformation("Host restart already scheduled; updated reason: {Reason}", reason);
                return;
            }

            _isRestartScheduled = true;
            _logger?.LogInformation("Scheduling host restart: {Reason} (spawn enabled: {SpawnEnabled})", reason, _enableProcessSpawn);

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
                            Process.Start(psi);
                        }
                        _lifetime?.StopApplication();
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Failed to spawn new host process during restart");
                    }
                });
            }
        }
    }
}
