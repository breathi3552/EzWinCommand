using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public class PluginInstance
{
    public required PluginManifest Manifest { get; init; }
    public required IPlugin Plugin { get; init; }
    public required PluginDescriptor Descriptor { get; set; }
    public required PluginLoadContext LoadContext { get; init; }
    public bool IsEnabled { get; set; } = true;
}
