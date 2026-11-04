using EzWin.PluginAbstractions;

namespace EzWin.Host.Execution;

public interface ICommandDispatcher
{
    Task<CommandResult> DispatchAsync(
        string pluginId,
        string commandId,
        string? argsJson,
        CancellationToken callerCancellationToken = default);
}
