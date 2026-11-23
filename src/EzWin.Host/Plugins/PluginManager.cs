using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Host.Execution;
using EzWin.Host.Hosting;
using EzWin.Host.Resources;
using EzWin.Host.State;
using EzWin.Host.Storage;
using EzWin.PluginAbstractions;
using EzWin.Protocol;
using Json.Schema;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EzWin.Host.Plugins;

public class PluginManager : IHostedService
{
    private readonly PluginOptions _options;
    private readonly IServiceProvider _serviceProvider;
    private readonly IStateHub _stateHub;
    private readonly IResourceStore _resourceStore;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PluginManager> _logger;
    private readonly IHostRestartCoordinator? _restartCoordinator;

    private readonly ConcurrentDictionary<string, PluginInstance> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _configs = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _configLock = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;

    public PluginManager(
        IOptions<PluginOptions> options,
        IServiceProvider serviceProvider,
        IStateHub stateHub,
        IResourceStore resourceStore,
        ILoggerFactory loggerFactory,
        ILogger<PluginManager> logger,
        IHostRestartCoordinator? restartCoordinator = null)
    {
        _options = options.Value;
        _serviceProvider = serviceProvider;
        _stateHub = stateHub;
        _resourceStore = resourceStore;
        _loggerFactory = loggerFactory;
        _logger = logger;
        _restartCoordinator = restartCoordinator;
    }

    public string GetDataDirectory() => HostStoragePaths.ResolveDataDirectory(_options);

    public string GetPluginsDirectory() => HostStoragePaths.ResolvePluginsDirectory(_options);

    public string GetBundledPluginsDirectory() => HostStoragePaths.ResolveBundledPluginsDirectory(_options);

    public bool ShouldIncludeBundledPlugins()
    {
        if (_options.IncludeBundledPlugins.HasValue)
        {
            return _options.IncludeBundledPlugins.Value;
        }

        if (!string.IsNullOrWhiteSpace(_options.BundledDirectory))
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(_options.Directory);
    }

    public List<(string PluginDir, PluginManifest Manifest, bool IsBundled)> DiscoverPlugins()
    {
        var userDir = GetPluginsDirectory();
        Directory.CreateDirectory(userDir);
        var userPlugins = PluginPackageScanner.Scan(userDir, isBundled: false);

        if (!ShouldIncludeBundledPlugins())
        {
            return userPlugins;
        }

        var bundledDir = GetBundledPluginsDirectory();
        var bundledPlugins = Directory.Exists(bundledDir)
            ? PluginPackageScanner.Scan(bundledDir, isBundled: true)
            : new List<(string PluginDir, PluginManifest Manifest, bool IsBundled)>();

        var discovered = new List<(string PluginDir, PluginManifest Manifest, bool IsBundled)>(userPlugins);
        var seenIds = new HashSet<string>(userPlugins.Select(p => p.Manifest.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var bundled in bundledPlugins)
        {
            if (bundled.Manifest.Id.StartsWith("test.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (seenIds.Add(bundled.Manifest.Id))
            {
                discovered.Add(bundled);
            }
            else
            {
                _logger.LogInformation(
                    "Plugin '{PluginId}' found in user directory '{UserDir}', skipping bundled version at '{BundledDir}'",
                    bundled.Manifest.Id, userDir, bundled.PluginDir);
            }
        }

        return discovered;
    }


    public string GetConfigDirectory() => HostStoragePaths.ResolveConfigDirectory(_options);
    public string GetHostConfigPath() => Path.Combine(GetConfigDirectory(), "host.json");
    public string GetPluginConfigPath(string pluginId) => Path.Combine(GetConfigDirectory(), $"{pluginId}.json");

    public HostConfigDto LoadHostConfig()
    {
        lock (_configLock)
        {
            var path = GetHostConfigPath();
            if (!File.Exists(path))
            {
                return new HostConfigDto();
            }
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<HostConfigDto>(json) ?? new HostConfigDto();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load host config from {Path}", path);
                return new HostConfigDto();
            }
        }
    }

    public void SaveHostConfig(HostConfigDto config)
    {
        lock (_configLock)
        {
            var path = GetHostConfigPath();
            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(path, json);
        }
    }

    public static void AtomicWriteFile(string filePath, string content)
    {
        AtomicFileWriter.WriteAllText(filePath, content);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scanDir = GetPluginsDirectory();
        Directory.CreateDirectory(scanDir);

        _logger.LogInformation("Scanning plugins directory: {Directory}", scanDir);
        var hostConfig = LoadHostConfig();
        var disabledSet = new HashSet<string>(hostConfig.DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        var discovered = DiscoverPlugins();
        _logger.LogInformation("Found {Count} candidate plugin packages", discovered.Count);

        foreach (var (pluginDir, manifest, isBundled) in discovered)
        {
            try
            {
                var isDisabled = disabledSet.Contains(manifest.Id);
                await LoadAndInitializePluginAsync(pluginDir, manifest, isDisabled, isBundled, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load plugin '{PluginId}' from '{PluginDir}'", manifest.Id, pluginDir);
                _plugins[manifest.Id] = new PluginInstance
                {
                    Manifest = manifest,
                    Plugin = null!,
                    Descriptor = new PluginDescriptor(),
                    LoadContext = null!,
                    PluginDir = pluginDir,
                    IsEnabled = false,
                    IsBundled = isBundled,
                    Status = "Faulted",
                    FaultReason = ex.Message
                };
            }
        }

        _stateHub.NotifyCatalogChanged();

        try
        {
            _watcher = new FileSystemWatcher(scanDir)
            {
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                IncludeSubdirectories = true,
                EnableRaisingEvents = true
            };
            _watcher.Created += (_, _) => OnDirectoryChanged();
            _watcher.Changed += (_, _) => OnDirectoryChanged();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to initialize FileSystemWatcher on {Directory}", scanDir);
        }
    }

    private void OnDirectoryChanged()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = new Timer(async _ =>
        {
            try
            {
                await ScanAndLoadNewPluginsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during dynamic scan of plugins directory");
            }
        }, null, 500, Timeout.Infinite);
    }

    private async Task ScanAndLoadNewPluginsAsync()
    {
        var discovered = DiscoverPlugins();
        var newLoaded = false;
        var hostConfig = LoadHostConfig();
        var disabledSet = new HashSet<string>(hostConfig.DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        foreach (var (pluginDir, manifest, isBundled) in discovered)
        {
            if (!_plugins.ContainsKey(manifest.Id))
            {
                try
                {
                    var isDisabled = disabledSet.Contains(manifest.Id);
                    await LoadAndInitializePluginAsync(pluginDir, manifest, isDisabled, isBundled, CancellationToken.None);
                    newLoaded = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to dynamically load plugin '{PluginId}' from '{PluginDir}'", manifest.Id, pluginDir);
                }
            }
        }

        if (newLoaded)
        {
            _stateHub.NotifyCatalogChanged();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _watcher?.Dispose();
        _debounceTimer?.Dispose();

        _logger.LogInformation("Stopping all active plugins...");
        foreach (var plugin in _plugins.Values)
        {
            if (plugin.Plugin != null && plugin.IsEnabled)
            {
                try
                {
                    await plugin.Plugin.StopAsync(cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while stopping plugin '{PluginId}'", plugin.Manifest?.Id);
                }
            }

            try
            {
                plugin.LoadContext?.Unload();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error while unloading context for plugin '{PluginId}'", plugin.Manifest?.Id);
            }
        }
        _plugins.Clear();
    }

    public Task<PluginInstance> LoadAndInitializePluginAsync(
        string pluginDir,
        PluginManifest manifest,
        bool isDisabled,
        CancellationToken cancellationToken)
        => LoadAndInitializePluginAsync(pluginDir, manifest, isDisabled, false, cancellationToken);

    public async Task<PluginInstance> LoadAndInitializePluginAsync(
        string pluginDir,
        PluginManifest manifest,
        bool isDisabled,
        bool isBundled,
        CancellationToken cancellationToken)
    {
        var entryAssemblyPath = Path.Combine(pluginDir, manifest.EntryAssembly);
        if (!File.Exists(entryAssemblyPath))
        {
            throw new FileNotFoundException($"Plugin entry assembly not found: {entryAssemblyPath}");
        }

        // Preload config from data/config/<plugin-id>.json if available
        var pluginConfigFile = GetPluginConfigPath(manifest.Id);
        if (File.Exists(pluginConfigFile))
        {
            try
            {
                var cfg = File.ReadAllText(pluginConfigFile);
                _configs[manifest.Id] = cfg;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read initial config for plugin '{PluginId}'", manifest.Id);
            }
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
        var hostContext = new PluginHostContext(manifest.Id, this, _stateHub, _resourceStore, _loggerFactory);

        if (!isDisabled)
        {
            await plugin.InitializeAsync(hostContext, cancellationToken);
        }

        var descriptor = plugin.Describe();

        var instance = new PluginInstance
        {
            Manifest = manifest,
            Plugin = plugin,
            Descriptor = descriptor,
            HostContext = hostContext,
            LoadContext = loadContext,
            PluginDir = pluginDir,
            IsEnabled = !isDisabled,
            IsBundled = isBundled,
            Status = isDisabled ? "Disabled" : "Ready"
        };

        _plugins[manifest.Id] = instance;
        _logger.LogInformation("Successfully loaded plugin '{PluginId}' ({Name} v{Version}), Status: {Status}",
            manifest.Id, manifest.Name, manifest.Version, instance.Status);

        return instance;
    }

    public PluginInstance? GetPlugin(string pluginId)
    {
        _plugins.TryGetValue(pluginId, out var instance);
        return instance;
    }

    public IReadOnlyCollection<PluginInstance> GetAllPlugins() => _plugins.Values.ToList();

    public AdminPluginListResponse GetAdminPlugins()
    {
        var list = new List<AdminPluginItemDto>();
        foreach (var inst in _plugins.Values)
        {
            var isPendingDelete = !string.IsNullOrEmpty(inst.PluginDir) && File.Exists(Path.Combine(inst.PluginDir, ".pending-delete"));
            var hasStagingUpdate = !string.IsNullOrEmpty(inst.PluginDir) && Directory.Exists(inst.PluginDir + ".staging");

            list.Add(new AdminPluginItemDto
            {
                Id = inst.Manifest?.Id ?? Path.GetFileName(inst.PluginDir),
                Name = inst.Manifest?.Name ?? Path.GetFileName(inst.PluginDir),
                Version = inst.Manifest?.Version ?? "0.0.0",
                Description = inst.Manifest?.Description,
                Status = inst.Status,
                IsEnabled = inst.IsEnabled,
                IsBundled = inst.IsBundled,
                IsPendingDelete = isPendingDelete,
                HasStagingUpdate = hasStagingUpdate,
                FaultReason = inst.FaultReason,
                ConfigSchema = inst.Descriptor?.ConfigSchema
            });
        }
        return new AdminPluginListResponse { Plugins = list };
    }

    public async Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId)
    {
        if (!_plugins.TryGetValue(pluginId, out var instance))
        {
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = "NotFound",
                IsEnabled = false,
                Message = $"未找到插件 '{pluginId}'。"
            };
        }

        if (!instance.IsEnabled)
        {
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = instance.Status,
                IsEnabled = false,
                Message = "插件已处于禁用状态。"
            };
        }

        if (instance.Plugin != null)
        {
            try
            {
                await instance.Plugin.StopAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while stopping plugin '{PluginId}'", pluginId);
            }
        }

        instance.IsEnabled = false;
        instance.Status = "Disabled";

        _stateHub.RemovePluginState(pluginId);
        _stateHub.NotifyCatalogChanged();

        var hostConfig = LoadHostConfig();
        if (!hostConfig.DisabledPlugins.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
        {
            hostConfig.DisabledPlugins.Add(pluginId);
            SaveHostConfig(hostConfig);
        }

        return new PluginLifecycleResponse
        {
            PluginId = pluginId,
            Status = "Disabled",
            IsEnabled = false,
            Message = $"插件 '{pluginId}' 已成功禁用。"
        };
    }

    public async Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId)
    {
        if (!_plugins.TryGetValue(pluginId, out var instance))
        {
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = "NotFound",
                IsEnabled = false,
                Message = $"未找到插件 '{pluginId}'。"
            };
        }

        if (instance.IsEnabled && instance.Status == "Ready")
        {
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = "Ready",
                IsEnabled = true,
                Message = "插件已处于启用状态。"
            };
        }

        if (instance.Plugin != null)
        {
            try
            {
                var hostContext = new PluginHostContext(instance.Manifest.Id, this, _stateHub, _resourceStore, _loggerFactory);
                await instance.Plugin.InitializeAsync(hostContext, CancellationToken.None);
                instance.HostContext = hostContext;
                instance.Descriptor = instance.Plugin.Describe();
                instance.IsEnabled = true;
                instance.Status = "Ready";
                instance.FaultReason = null;
            }
            catch (Exception ex)
            {
                instance.Status = "Faulted";
                instance.FaultReason = ex.Message;
                _logger.LogError(ex, "Failed to re-initialize plugin '{PluginId}'", pluginId);
                return new PluginLifecycleResponse
                {
                    PluginId = pluginId,
                    Status = "Faulted",
                    IsEnabled = false,
                    Message = $"启用插件失败：{ex.Message}"
                };
            }
        }

        var hostConfig = LoadHostConfig();
        if (hostConfig.DisabledPlugins.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            SaveHostConfig(hostConfig);
        }

        _stateHub.NotifyCatalogChanged();

        return new PluginLifecycleResponse
        {
            PluginId = pluginId,
            Status = "Ready",
            IsEnabled = true,
            Message = $"插件 '{pluginId}' 已成功启用。"
        };
    }

    public async Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId)
    {
        var scanDir = GetPluginsDirectory();
        var targetPluginDir = Path.Combine(scanDir, pluginId);

        if (!_plugins.TryGetValue(pluginId, out var instance) && !Directory.Exists(targetPluginDir))
        {
            return new PluginUninstallResponse
            {
                PluginId = pluginId,
                Success = false,
                RestartRequired = false,
                Message = $"未找到插件 '{pluginId}'。"
            };
        }

        if (instance != null && instance.IsBundled)
        {
            return new PluginUninstallResponse
            {
                PluginId = pluginId,
                Success = false,
                RestartRequired = false,
                Message = "内置官方插件不支持卸载，可将其禁用。"
            };
        }

        if (instance != null && instance.Plugin != null && instance.IsEnabled)
        {
            try
            {
                await instance.Plugin.StopAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while stopping plugin '{PluginId}' prior to uninstall", pluginId);
            }
            instance.IsEnabled = false;
            instance.Status = "Disabled";
            _stateHub.RemovePluginState(pluginId);
            _stateHub.NotifyCatalogChanged(pluginId);
        }

        var pluginDir = instance?.PluginDir ?? targetPluginDir;
        if (Directory.Exists(pluginDir))
        {
            var pendingDeleteFile = Path.Combine(pluginDir, ".pending-delete");
            File.WriteAllText(pendingDeleteFile, DateTime.UtcNow.ToString("O"));
        }

        if (instance != null)
        {
            instance.IsPendingDelete = true;
        }

        _restartCoordinator?.ScheduleRestart($"Plugin '{pluginId}' marked for uninstall");

        return new PluginUninstallResponse
        {
            PluginId = pluginId,
            Success = true,
            RestartRequired = true,
            Message = "插件已标记为卸载，需重启后台服务以彻底清理文件。"
        };
    }

    public CatalogResponse GetCatalog()
    {
        var response = new CatalogResponse();
        foreach (var instance in _plugins.Values)
        {
            if (!instance.IsEnabled || instance.Manifest == null) continue;

            var descriptor = instance.Descriptor;
            var pluginDto = new PluginCatalogItemDto
            {
                Id = instance.Manifest.Id,
                Name = instance.Manifest.Name,
                Version = instance.Manifest.Version,
                Description = instance.Manifest.Description,
                IsBundled = instance.IsBundled,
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

    public void NotifyCatalogChanged()
    {
        _stateHub.NotifyCatalogChanged();
    }

    public void NotifyPluginCatalogChanged(string pluginId)
    {
        if (!string.IsNullOrWhiteSpace(pluginId) && _plugins.TryGetValue(pluginId, out var instance) && instance.Plugin != null)
        {
            try
            {
                instance.Descriptor = instance.Plugin.Describe();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to re-describe plugin '{PluginId}' after catalog changed", pluginId);
            }
        }

        _stateHub.NotifyCatalogChanged(pluginId);
    }

    public Task SavePluginConfigFromPluginAsync(string pluginId, JsonElement config, CancellationToken cancellationToken = default)
    {
        if (!_plugins.TryGetValue(pluginId, out var instance))
        {
            throw new KeyNotFoundException($"Plugin '{pluginId}' not found.");
        }

        var configJson = JsonSerializer.Serialize(config, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        if (!string.IsNullOrWhiteSpace(instance.Descriptor.ConfigSchema))
        {
            var validationError = ValidateJsonSchema(instance.Descriptor.ConfigSchema, configJson);
            if (validationError != null)
            {
                throw new ArgumentException(validationError);
            }
        }

        var configPath = GetPluginConfigPath(pluginId);
        AtomicWriteFile(configPath, configJson);
        _configs[pluginId] = configJson;

        return Task.CompletedTask;
    }

    public JsonElement? GetPeerPluginState(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId)) return null;
        if (!_plugins.TryGetValue(pluginId, out var instance) || !instance.IsEnabled)
        {
            return null;
        }

        var rawState = _stateHub.GetPluginState(pluginId);
        if (rawState == null) return null;

        if (rawState is JsonElement elem) return elem;

        try
        {
            return JsonSerializer.SerializeToElement(rawState);
        }
        catch
        {
            return null;
        }
    }

    public void BroadcastPeerStateChanged(string sourcePluginId, object state)
    {
        JsonElement stateElement;
        try
        {
            stateElement = state is JsonElement elem ? elem : JsonSerializer.SerializeToElement(state);
        }
        catch
        {
            return;
        }

        foreach (var (id, instance) in _plugins)
        {
            if (string.Equals(id, sourcePluginId, StringComparison.OrdinalIgnoreCase)) continue;
            instance.HostContext?.NotifyPeerStateChanged(sourcePluginId, stateElement);
        }
    }

    public string? GetPluginConfigJson(string pluginId)
    {
        if (_configs.TryGetValue(pluginId, out var config))
        {
            return config;
        }

        var configPath = GetPluginConfigPath(pluginId);
        if (File.Exists(configPath))
        {
            try
            {
                var content = File.ReadAllText(configPath);
                _configs[pluginId] = content;
                return content;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read config from file for plugin '{PluginId}'", pluginId);
            }
        }

        return null;
    }

    public async Task<(bool Success, string? ErrorMessage, int StatusCode)> UpdatePluginConfigAsync(
        string pluginId,
        string configJson,
        CancellationToken cancellationToken = default)
    {
        if (!_plugins.TryGetValue(pluginId, out var instance))
        {
            return (false, $"Plugin '{pluginId}' not found.", StatusCodes.Status404NotFound);
        }

        // Validate ConfigSchema if declared
        if (!string.IsNullOrWhiteSpace(instance.Descriptor.ConfigSchema))
        {
            var validationError = ValidateJsonSchema(instance.Descriptor.ConfigSchema, configJson);
            if (validationError != null)
            {
                return (false, validationError, StatusCodes.Status400BadRequest);
            }
        }

        // Atomic write to data/config/<plugin-id>.json
        var configPath = GetPluginConfigPath(pluginId);
        AtomicWriteFile(configPath, configJson);

        // Update in-memory
        _configs[pluginId] = configJson;

        // Trigger hot reload on plugin
        if (instance.Plugin != null && instance.IsEnabled)
        {
            try
            {
                await instance.Plugin.OnConfigChangedAsync(configJson, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while notifying OnConfigChangedAsync for plugin '{PluginId}'", pluginId);
            }
        }

        return (true, null, StatusCodes.Status200OK);
    }

    private static string? ValidateJsonSchema(string schemaJson, string json)
    {
        try
        {
            var schema = JsonSchema.FromText(schemaJson);
            var node = JsonNode.Parse(json);
            var results = schema.Evaluate(node, new EvaluationOptions
            {
                OutputFormat = OutputFormat.List
            });

            if (!results.IsValid)
            {
                var errors = results.Details
                    .Where(d => d.HasErrors && d.Errors != null)
                    .SelectMany(d => d.Errors!.Select(e => $"{e.Key}: {e.Value}"));
                return $"Config schema validation failed: {string.Join("; ", errors)}";
            }

            return null;
        }
        catch (JsonException ex)
        {
            return $"Invalid JSON format: {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"Validation failed: {ex.Message}";
        }
    }

    public void SetPluginConfig(string pluginId, string configJson)
    {
        _configs[pluginId] = configJson;
    }

    public async Task<PluginImportResponse> ImportPluginPackageAsync(Stream zipStream, CancellationToken cancellationToken = default)
    {
        var scanDir = GetPluginsDirectory();
        Directory.CreateDirectory(scanDir);

        var tempExtractDir = Path.Combine(Path.GetTempPath(), "EzWin_Import_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var memStream = new MemoryStream();
            await zipStream.CopyToAsync(memStream, cancellationToken);
            memStream.Position = 0;

            using (var archive = new ZipArchive(memStream, ZipArchiveMode.Read))
            {
                archive.ExtractToDirectory(tempExtractDir);
            }

            // Find plugin.json
            var pluginRootDir = tempExtractDir;
            var manifestPath = Path.Combine(pluginRootDir, "plugin.json");
            if (!File.Exists(manifestPath))
            {
                var subDirs = Directory.GetDirectories(tempExtractDir);
                var candidate = subDirs.FirstOrDefault(d => File.Exists(Path.Combine(d, "plugin.json")));
                if (candidate != null)
                {
                    pluginRootDir = candidate;
                    manifestPath = Path.Combine(candidate, "plugin.json");
                }
                else
                {
                    throw new InvalidDataException("Invalid plugin package: 'plugin.json' was not found.");
                }
            }

            var manifestJson = await File.ReadAllTextAsync(manifestPath, cancellationToken);
            var manifest = JsonSerializer.Deserialize<PluginManifest>(manifestJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? throw new InvalidDataException("Failed to parse plugin.json.");

            if (string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.EntryAssembly))
            {
                throw new InvalidDataException("plugin.json must contain valid 'id' and 'entryAssembly'.");
            }

            var targetPluginDir = Path.Combine(scanDir, manifest.Id);
            var stagingDir = Path.Combine(scanDir, $"{manifest.Id}.staging");

            // Check if plugin is already loaded or installed
            if (_plugins.TryGetValue(manifest.Id, out var existingInstance) || Directory.Exists(targetPluginDir))
            {
                // Existing plugin -> Stage update
                if (Directory.Exists(stagingDir))
                {
                    Directory.Delete(stagingDir, true);
                }
                Directory.CreateDirectory(stagingDir);
                CopyDirectory(pluginRootDir, stagingDir);

                if (existingInstance != null)
                {
                    existingInstance.HasStagingUpdate = true;
                }

                _restartCoordinator?.ScheduleRestart($"Plugin '{manifest.Id}' staged for update");

                return new PluginImportResponse
                {
                    PluginId = manifest.Id,
                    Success = true,
                    RestartRequired = true,
                    Message = "插件更新已暂存，需重启后台服务后生效。"
                };
            }

            // New plugin -> Zero-restart live import
            Directory.CreateDirectory(targetPluginDir);
            CopyDirectory(pluginRootDir, targetPluginDir);

            await LoadAndInitializePluginAsync(targetPluginDir, manifest, isDisabled: false, cancellationToken);
            _stateHub.NotifyCatalogChanged();

            return new PluginImportResponse
            {
                PluginId = manifest.Id,
                Success = true,
                RestartRequired = false,
                Message = "插件导入并激活成功。"
            };
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempExtractDir))
                {
                    Directory.Delete(tempExtractDir, true);
                }
            }
            catch
            {
                // Best effort temp cleanup
            }
        }
    }

    public static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
        }
    }
}
