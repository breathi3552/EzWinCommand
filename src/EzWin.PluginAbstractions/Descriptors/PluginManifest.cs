namespace EzWin.PluginAbstractions;

public class PluginManifest
{
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string EntryAssembly { get; set; } = string.Empty;
    public string MinHostVersion { get; set; } = "1.0.0";
}
