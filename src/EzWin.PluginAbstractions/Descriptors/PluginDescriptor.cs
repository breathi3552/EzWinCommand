using EzWin.PluginAbstractions.Ui;

namespace EzWin.PluginAbstractions;

public class PluginDescriptor
{
    public IReadOnlyList<CommandDescriptor> Commands { get; set; } = Array.Empty<CommandDescriptor>();
    public string? StateSchema { get; set; }
    public object? InitialState { get; set; }
    public string? ConfigSchema { get; set; }
    public UiDescriptor? Ui { get; set; }
}
