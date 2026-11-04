namespace EzWin.PluginAbstractions;

public class CommandDescriptor
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ParametersSchema { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public bool AllowConcurrent { get; set; } = false;
}
