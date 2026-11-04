namespace EzWin.PluginAbstractions;

public interface IPlugin
{
    PluginDescriptor Describe();
    Task InitializeAsync(IPluginHostContext hostContext, CancellationToken cancellationToken);
    Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken);
    Task<CommandResult> ExecuteAsync(string commandId, string? argsJson, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
