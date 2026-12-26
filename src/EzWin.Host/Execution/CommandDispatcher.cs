using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.PluginAbstractions;
using EzWin.Host.Plugins;
using Json.Schema;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EzWin.Host.Execution;

public class CommandDispatcher : ICommandDispatcher
{
    private readonly PluginManager _pluginManager;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<CommandDispatcher> _logger;

    public CommandDispatcher(
        PluginManager pluginManager,
        IHostApplicationLifetime lifetime,
        ILogger<CommandDispatcher> logger)
    {
        _pluginManager = pluginManager;
        _lifetime = lifetime;
        _logger = logger;
    }

    public async Task<CommandResult> DispatchAsync(
        string pluginId,
        string commandId,
        string? argsJson,
        CancellationToken callerCancellationToken = default)
    {
        var plugin = _pluginManager.GetPlugin(pluginId);
        if (plugin == null)
        {
            return CommandResult.Fail($"未找到插件“{pluginId}”。", "PLUGIN_NOT_FOUND");
        }

        if (!plugin.IsEnabled)
        {
            return Disabled(pluginId);
        }

        var command = plugin.Descriptor.Commands.FirstOrDefault(c => string.Equals(c.Id, commandId, StringComparison.OrdinalIgnoreCase));
        if (command == null)
        {
            return CommandResult.Fail($"Command '{commandId}' was not found on plugin '{pluginId}'", "COMMAND_NOT_FOUND");
        }

        // Schema validation
        if (!string.IsNullOrWhiteSpace(command.ParametersSchema))
        {
            var validationError = ValidateArguments(command.ParametersSchema, argsJson);
            if (validationError != null)
            {
                return CommandResult.Fail(validationError, "INVALID_ARGUMENTS");
            }
        }

        var allowConcurrent = command.AllowConcurrent;

        // Independent server timeout protection
        var timeoutSeconds = command.TimeoutSeconds > 0 ? command.TimeoutSeconds : 30;
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linkedCts = callerCancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, _lifetime.ApplicationStopping, callerCancellationToken)
            : CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, _lifetime.ApplicationStopping);

        if (!plugin.TryBeginCommand(allowConcurrent, out var enabled))
        {
            return enabled
                ? CommandResult.Fail($"插件“{pluginId}”正在执行其他命令。", "PLUGIN_BUSY")
                : Disabled(pluginId);
        }

        // Timeout bounds the caller's wait even when plugin code starts synchronously
        // or does not cooperate with cancellation. Keep its slot until it really exits.
        var token = linkedCts.Token;
        var execution = Task.Run(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                _logger.LogInformation("Executing command '{PluginId}/{CommandId}'", pluginId, command.Id);
                return await plugin.Plugin.ExecuteAsync(command.Id, argsJson, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error executing command '{PluginId}/{CommandId}'", pluginId, command.Id);
                return CommandResult.Fail("插件执行命令时发生错误。", "EXECUTION_ERROR");
            }
            finally
            {
                plugin.EndCommand(allowConcurrent);
            }
        });

        try
        {
            var result = await execution.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            _logger.LogWarning("Command '{PluginId}/{CommandId}' timed out after {Timeout}s", pluginId, commandId, timeoutSeconds);
            return CommandResult.Fail($"Command execution timed out after {timeoutSeconds}s", "TIMEOUT");
        }
        catch (OperationCanceledException) when (_lifetime.ApplicationStopping.IsCancellationRequested)
        {
            _logger.LogWarning("Command '{PluginId}/{CommandId}' cancelled due to host shutdown", pluginId, commandId);
            return CommandResult.Fail("Command execution cancelled due to host shutdown", "HOST_SHUTDOWN");
        }
        catch (OperationCanceledException) when (callerCancellationToken.IsCancellationRequested)
        {
            return CommandResult.Fail("Command execution cancelled by the calling plugin", "COMMAND_CANCELLED");
        }
    }

    private static CommandResult Disabled(string pluginId) =>
        CommandResult.Fail($"插件“{pluginId}”当前已被禁用。", "PLUGIN_DISABLED");

    private static string? ValidateArguments(string schemaJson, string? argsJson)
    {
        try
        {
            var schema = JsonSchema.FromText(schemaJson);
            JsonNode? node = null;
            if (!string.IsNullOrWhiteSpace(argsJson))
            {
                node = JsonNode.Parse(argsJson);
            }
            else
            {
                node = JsonNode.Parse("{}");
            }

            var results = schema.Evaluate(node, new EvaluationOptions
            {
                OutputFormat = OutputFormat.List
            });

            if (!results.IsValid)
            {
                var errors = results.Details
                    .Where(d => d.HasErrors && d.Errors != null)
                    .SelectMany(d => d.Errors!.Select(e => $"{e.Key}: {e.Value}"));
                return $"Schema validation failed: {string.Join("; ", errors)}";
            }

            return null;
        }
        catch (JsonException ex)
        {
            return $"Invalid JSON arguments: {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"Schema evaluation error: {ex.Message}";
        }
    }
}
