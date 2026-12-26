using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public class PluginInstance
{
    private readonly object _executionLock = new();
    private volatile bool _isEnabled = true;
    private int _activeCommands;
    private bool _hasExclusiveCommand;

    public required PluginManifest Manifest { get; init; }
    public required IPlugin Plugin { get; init; }
    public required PluginDescriptor Descriptor { get; set; }
    public required PluginLoadContext LoadContext { get; init; }
    public PluginHostContext? HostContext { get; set; }
    public required string PluginDir { get; init; }
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            lock (_executionLock)
            {
                _isEnabled = value;
            }
        }
    }
    public bool IsBundled { get; set; }
    public string Status { get; set; } = "Ready";
    public string? FaultReason { get; set; }
    public bool HasStagingUpdate { get; set; }
    public bool IsPendingDelete { get; set; }

    internal bool TryBeginCommand(bool allowConcurrent, out bool enabled, bool requireEnabled = true)
    {
        lock (_executionLock)
        {
            enabled = _isEnabled;
            if ((requireEnabled && !enabled) || _hasExclusiveCommand || (!allowConcurrent && _activeCommands != 0))
            {
                return false;
            }

            _activeCommands++;
            _hasExclusiveCommand = !allowConcurrent;
            return true;
        }
    }

    internal void EndCommand(bool allowConcurrent)
    {
        lock (_executionLock)
        {
            _activeCommands--;
            if (!allowConcurrent)
            {
                _hasExclusiveCommand = false;
            }
        }
    }
}
