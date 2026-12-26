using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public class PluginInstance
{
    private readonly object _executionLock = new();
    private volatile bool _isEnabled = true;
    private int _activeOperations;
    private bool _hasExclusiveOperation;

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

    internal Task<CommandResult>? TryStartCommand(
        CommandDescriptor command, Func<Task<CommandResult>> execute, out bool enabled)
    {
        var allowConcurrent = command.AllowConcurrent;
        if (!TryOccupy(allowConcurrent, requireEnabled: true, out enabled)) return null;

        // A command that starts synchronously must not block the dispatcher's deadline.
        return ReleaseAfterAsync(Task.Run(execute), allowConcurrent);
    }

    internal Task<Exception?>? TryWriteConfiguration(
        string configJson, Action persist, CancellationToken cancellationToken)
    {
        if (!TryOccupy(allowConcurrent: false, requireEnabled: false, out var enabled)) return null;

        return ReleaseAfterAsync(PersistAndApplyAsync(), allowConcurrent: false);

        async Task<Exception?> PersistAndApplyAsync()
        {
            // Persist desired configuration before the hook so all reads agree.
            persist();
            if (!enabled) return null;

            try
            {
                await Plugin.OnConfigChangedAsync(configJson, cancellationToken);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }
    }

    private bool TryOccupy(bool allowConcurrent, bool requireEnabled, out bool enabled)
    {
        lock (_executionLock)
        {
            enabled = _isEnabled;
            if ((requireEnabled && !enabled) || _hasExclusiveOperation || (!allowConcurrent && _activeOperations != 0))
            {
                return false;
            }

            _activeOperations++;
            _hasExclusiveOperation = !allowConcurrent;
            return true;
        }
    }

    private async Task<TResult> ReleaseAfterAsync<TResult>(Task<TResult> execution, bool allowConcurrent)
    {
        try
        {
            return await execution.ConfigureAwait(false);
        }
        finally
        {
            lock (_executionLock)
            {
                _activeOperations--;
                if (!allowConcurrent)
                {
                    _hasExclusiveOperation = false;
                }
            }
        }
    }
}
