using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public class PluginInstance
{
    public required PluginManifest Manifest { get; init; }
    public required IPlugin Plugin { get; init; }
    public required PluginDescriptor Descriptor { get; set; }
    public required PluginLoadContext LoadContext { get; init; }
    public PluginHostContext? HostContext { get; set; }
    public required string PluginDir { get; init; }
    public bool IsEnabled { get; set; } = true;
    public bool IsBundled { get; set; }
    public string Status { get; set; } = "Ready";
    public string? FaultReason { get; set; }
    public bool HasStagingUpdate { get; set; }
    public bool IsPendingDelete { get; set; }
}
