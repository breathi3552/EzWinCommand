using System.Collections.Concurrent;
using System.Reflection;
using EzWin.Host.Execution;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Plugins;

public class PluginManager : IHostedService
{
    private readonly PluginOptions _options;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PluginManager> _logger;

    private readonly ConcurrentDictionary<string, PluginInstance> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _configs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (byte[] Content, string ContentType)> _resources = new();
    private readonly ConcurrentDictionary<string, object> _states = new(StringComparer.OrdinalIgnoreCase);

    public PluginManager(
        IOptions<PluginOptions> options,
        IServiceProvider serviceProvider,
        ILoggerFactory loggerFactory,
        ILogger<PluginManager> logger)
    {
        _options = options.Value;
        _serviceProvider = serviceProvider;
        _loggerFactory = loggerFactory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scanDir = string.IsNullOrWhiteSpace(_options.Directory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand", "plugins")
            : _options.Directory;

        _logger.LogInformation("Scanning plugins directory: {Directory}", scanDir);
        var discovered = PluginPackageScanner.Scan(scanDir);
        _logger.LogInformation("Found {Count} candidate plugin packages", discovered.Count);

        foreach (var (pluginDir, manifest) in discovered)
        {
            try
            {
                await LoadAndInitializePluginAsync(pluginDir, manifest, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load plugin '{PluginId}' from '{PluginDir}'", manifest.Id, pluginDir);
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping all active plugins...");
        foreach (var plugin in _plugins.Values)
        {
            try
            {
                await plugin.Plugin.StopAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while stopping plugin '{PluginId}'", plugin.Manifest.Id);
            }
        }
        _plugins.Clear();
    }

    private async Task LoadAndInitializePluginAsync(string pluginDir, PluginManifest manifest, CancellationToken cancellationToken)
    {
        var entryAssemblyPath = Path.Combine(pluginDir, manifest.EntryAssembly);
        if (!File.Exists(entryAssemblyPath))
        {
            throw new FileNotFoundException($"Plugin entry assembly not found: {entryAssemblyPath}");
        }

        var loadContext = new PluginLoadContext(entryAssemblyPath);
        var assembly = loadContext.LoadFromAssemblyPath(entryAssemblyPath);

        var pluginType = assembly.GetExportedTypes()
            .FirstOrDefault(t => typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);

        if (pluginType == null)
        {
            throw new InvalidOperationException($"No implementation of IPlugin found in assembly '{entryAssemblyPath}'");
        }

        var plugin = (IPlugin)Activator.CreateInstance(pluginType)!;
        var hostContext = new PluginHostContext(manifest.Id, this, _loggerFactory);

        await plugin.InitializeAsync(hostContext, cancellationToken);
        var descriptor = plugin.Describe();

        var instance = new PluginInstance
        {
            Manifest = manifest,
            Plugin = plugin,
            Descriptor = descriptor,
            LoadContext = loadContext,
            IsEnabled = true
        };

        _plugins[manifest.Id] = instance;
        _logger.LogInformation("Successfully loaded plugin '{PluginId}' ({Name} v{Version})", manifest.Id, manifest.Name, manifest.Version);
    }

    public PluginInstance? GetPlugin(string pluginId)
    {
        _plugins.TryGetValue(pluginId, out var instance);
        return instance;
    }

    public IReadOnlyCollection<PluginInstance> GetAllPlugins() => _plugins.Values.ToList();

    public CatalogResponse GetCatalog()
    {
        var response = new CatalogResponse();
        foreach (var instance in _plugins.Values)
        {
            if (!instance.IsEnabled) continue;

            var descriptor = instance.Descriptor;
            var pluginDto = new PluginCatalogItemDto
            {
                Id = instance.Manifest.Id,
                Name = instance.Manifest.Name,
                Version = instance.Manifest.Version,
                Description = instance.Manifest.Description,
                Commands = descriptor.Commands.Select(c => new CommandCatalogItemDto
                {
                    Id = c.Id,
                    Title = c.Title,
                    Description = c.Description,
                    ParametersSchema = c.ParametersSchema,
                    TimeoutSeconds = c.TimeoutSeconds,
                    AllowConcurrent = c.AllowConcurrent
                }).ToList(),
                Ui = descriptor.Ui
            };

            response.Plugins.Add(pluginDto);
        }

        return response;
    }

    public Task<CommandResult> InvokeCommandAsync(
        string targetPluginId,
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        var dispatcher = _serviceProvider.GetRequiredService<ICommandDispatcher>();
        return dispatcher.DispatchAsync(targetPluginId, commandId, argsJson, cancellationToken);
    }

    public void HandlePluginStatePublished(string pluginId, object state)
    {
        _states[pluginId] = state;
        _logger.LogDebug("Plugin '{PluginId}' published new state", pluginId);
    }

    public string? GetPluginConfigJson(string pluginId)
    {
        _configs.TryGetValue(pluginId, out var config);
        return config;
    }

    public void StoreResource(string hash, byte[] content, string contentType)
    {
        _resources[hash] = (content, contentType);
    }

    public (byte[] Content, string ContentType)? GetResource(string hash)
    {
        if (_resources.TryGetValue(hash, out var res))
        {
            return res;
        }
        return null;
    }
}
