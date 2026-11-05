namespace EzWin.Host.Plugins;

public class PluginOptions
{
    public const string SectionName = "Plugins";
    public string Directory { get; set; } = string.Empty;
    public string DataDirectory { get; set; } = string.Empty;
    public string BundledDirectory { get; set; } = string.Empty;
    public bool? IncludeBundledPlugins { get; set; }
}

