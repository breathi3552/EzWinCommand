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
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _watcherLock = new();
    private bool _started;
    private volatile bool _stopping;
    private long _lastPackageChange;
    private static readonly TimeSpan WatchDebounce = TimeSpan.FromMilliseconds(500);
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
        var userPlugins = PluginPackageScanner.Scan(userDir, isBundled: false, LogInvalidManifest);
        userPlugins.RemoveAll(p => !IsAllowedPluginId(p.Manifest.Id));

        if (!ShouldIncludeBundledPlugins())
        {
            return userPlugins;
        }

        var bundledDir = GetBundledPluginsDirectory();
        var bundledPlugins = Directory.Exists(bundledDir)
            ? PluginPackageScanner.Scan(bundledDir, isBundled: true, LogInvalidManifest)
            : new List<(string PluginDir, PluginManifest Manifest, bool IsBundled)>();

        var discovered = new List<(string PluginDir, PluginManifest Manifest, bool IsBundled)>(userPlugins);
        var seenIds = new HashSet<string>(userPlugins.Select(p => p.Manifest.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var bundled in bundledPlugins)
        {
            if (!IsAllowedPluginId(bundled.Manifest.Id))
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

    private void LogInvalidManifest(string path, Exception ex) =>
        _logger.LogWarning(ex, "Invalid plugin manifest at '{Path}'", path);

    private static bool IsAllowedPluginId(string id) =>
        PluginPackageScanner.IsValidPluginId(id) &&
        !id.StartsWith("test.", StringComparison.OrdinalIgnoreCase);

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
        HostConfigFile.Update(GetHostConfigPath(), current => current.DisabledPlugins = config.DisabledPlugins);
    }

    public static void AtomicWriteFile(string filePath, string content)
    {
        AtomicFileWriter.WriteAllText(filePath, content);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (_stopping) return;
            var scanDir = GetPluginsDirectory();
            Directory.CreateDirectory(scanDir);
            if (!_started)
            {
                PluginPackageScanner.ApplyPreStartupMaintenance(scanDir);
                _started = true;
                StartWatcher(scanDir);
            }

            await ScanAndLoadNewPluginsAsync(cancellationToken);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private void StartWatcher(string scanDir)
    {
        lock (_watcherLock)
        {
            if (_stopping) return;
            try
            {
                _debounceTimer = new Timer(RescanAfterQuietPeriod);
                _watcher = new FileSystemWatcher(scanDir)
                {
                    NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = true
                };
                _watcher.Created += (_, e) => OnDirectoryChanged(e.FullPath);
                _watcher.Changed += (_, e) => OnDirectoryChanged(e.FullPath);
                _watcher.Renamed += (_, e) => OnDirectoryChanged(e.FullPath);
                _watcher.Deleted += (_, e) => OnDirectoryChanged(e.FullPath);
                _watcher.Error += (_, _) => OnDirectoryChanged();
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                _watcher?.Dispose();
                _watcher = null;
                _debounceTimer?.Dispose();
                _debounceTimer = null;
                _logger.LogWarning(ex, "Failed to initialize FileSystemWatcher on {Directory}", scanDir);
            }
        }
    }

    private void OnDirectoryChanged(string? path = null)
    {
        if (path != null)
        {
            var relativePath = Path.GetRelativePath(GetPluginsDirectory(), path);
            var separator = relativePath.IndexOf(Path.DirectorySeparatorChar);
            var package = separator < 0 ? relativePath : relativePath[..separator];
            if (!IsAllowedPluginId(package)) return;
        }

        lock (_watcherLock)
        {
            _lastPackageChange = Environment.TickCount64;
            _debounceTimer?.Change(WatchDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    private async void RescanAfterQuietPeriod(object? unused)
    {
        await _lifecycle.WaitAsync();
        try
        {
            if (_stopping) return;
            lock (_watcherLock)
            {
                var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastPackageChange);
                if (elapsed < WatchDebounce)
                {
                    _debounceTimer?.Change(WatchDebounce - elapsed, Timeout.InfiniteTimeSpan);
                    return;
                }
            }
            await ScanAndLoadNewPluginsAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during dynamic scan of plugins directory");
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task ScanAndLoadNewPluginsAsync(CancellationToken cancellationToken)
    {
        var discovered = DiscoverPlugins();
        var disabled = new HashSet<string>(LoadHostConfig().DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        var catalogChanged = false;
        foreach (var (pluginDir, manifest, isBundled) in discovered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = GetPlugin(manifest.Id);
            if (previous?.Plugin != null || previous?.IsPendingDelete == true) continue;

            try
            {
                await LoadPluginCoreAsync(pluginDir, manifest, disabled.Contains(manifest.Id), isBundled, cancellationToken);
                catalogChanged = true;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to load plugin '{PluginId}' from '{PluginDir}'", manifest.Id, pluginDir);
                RecordLoadFailure(pluginDir, manifest, isBundled, ex);
                catalogChanged |= previous == null || previous.FaultReason != ex.Message;
            }
        }

        if (catalogChanged)
        {
            _stateHub.NotifyCatalogChanged();
        }
    }

    private void RecordLoadFailure(string pluginDir, PluginManifest manifest, bool isBundled, Exception ex)
    {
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

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_watcherLock)
        {
            _stopping = true;
            _watcher?.Dispose();
            _watcher = null;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }

        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            foreach (var plugin in _plugins.Values)
            {
                await StopPluginAsync(plugin, cancellationToken);
                plugin.LoadContext?.Unload();
            }
            _plugins.Clear();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task StopPluginAsync(PluginInstance instance, CancellationToken cancellationToken)
    {
        if (!instance.IsEnabled) return;
        instance.IsEnabled = false;
        instance.HostContext?.Deactivate();
        _stateHub.RemovePluginState(instance.Manifest.Id);
        try
        {
            await instance.Plugin.StopAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while stopping plugin '{PluginId}'", instance.Manifest.Id);
            instance.Status = "Faulted";
            instance.FaultReason = ex.Message;
        }
    }

    private async Task<T> WithLifecycleAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (_stopping)
            {
                throw new InvalidOperationException("Plugin manager is stopping.");
            }
            return await action();
        }
        finally
        {
            _lifecycle.Release();
        }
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
        return await WithLifecycleAsync(async () =>
        {
            var existing = GetPlugin(manifest.Id);
            if (existing?.Plugin != null)
            {
                return existing;
            }
            var instance = await LoadPluginCoreAsync(pluginDir, manifest, isDisabled, isBundled, cancellationToken);
            _stateHub.NotifyCatalogChanged(manifest.Id);
            return instance;
        }, cancellationToken);
    }

    private async Task<PluginInstance> LoadPluginCoreAsync(
        string pluginDir, PluginManifest manifest, bool isDisabled, bool isBundled, CancellationToken cancellationToken)
    {
        if (!IsAllowedPluginId(manifest.Id))
        {
            throw new InvalidDataException("Plugin id is not allowed in this directory.");
        }
        var entryAssemblyPath = PluginPackageScanner.ValidatePackage(pluginDir, manifest);

        var loadContext = new PluginLoadContext(entryAssemblyPath);
        try
        {
            var assembly = loadContext.LoadFromAssemblyPath(entryAssemblyPath);
            var pluginType = assembly.GetExportedTypes()
                .SingleOrDefault(t => typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            if (pluginType == null)
            {
                throw new InvalidOperationException($"No implementation of IPlugin found in assembly '{entryAssemblyPath}'");
            }

            var plugin = (IPlugin)Activator.CreateInstance(pluginType)!;
            var instance = new PluginInstance
            {
                Manifest = manifest,
                Plugin = plugin,
                Descriptor = new PluginDescriptor(),
                LoadContext = loadContext,
                PluginDir = pluginDir,
                IsEnabled = false,
                IsBundled = isBundled,
                Status = "Disabled"
            };
            _plugins[manifest.Id] = instance;
            if (isDisabled)
            {
                instance.Descriptor = plugin.Describe();
            }
            else
            {
                await StartPluginInstanceAsync(instance, cancellationToken);
            }
            _logger.LogInformation("Successfully loaded plugin '{PluginId}' ({Name} v{Version}), Status: {Status}",
                manifest.Id, manifest.Name, manifest.Version, instance.Status);
            return instance;
        }
        catch
        {
            _plugins.TryRemove(manifest.Id, out _);
            loadContext.Unload();
            throw;
        }
    }

    private async Task StartPluginInstanceAsync(PluginInstance instance, CancellationToken cancellationToken)
    {
        var pluginId = instance.Manifest.Id;
        var context = new PluginHostContext(pluginId, this, _stateHub, _resourceStore, _loggerFactory, initializing: true);
        try
        {
            await instance.Plugin.InitializeAsync(context, cancellationToken);
            instance.Descriptor = instance.Plugin.Describe();
            instance.HostContext = context;
            context.Activate();
            instance.FaultReason = null;
            instance.Status = "Ready";
            instance.IsEnabled = true;
        }
        catch
        {
            await CleanUpFailedActivationAsync(pluginId, instance.Plugin, context);
            throw;
        }
    }

    private async Task CleanUpFailedActivationAsync(string pluginId, IPlugin plugin, PluginHostContext context)
    {
        context.Deactivate();
        _stateHub.RemovePluginState(pluginId);
        try
        {
            await plugin.StopAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while cleaning up failed plugin '{PluginId}'", pluginId);
        }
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
        var userPluginsDirectory = GetPluginsDirectory();
        foreach (var inst in _plugins.Values)
        {
            var isPendingDelete = File.Exists(Path.Combine(inst.PluginDir, PluginPackageScanner.PendingDeleteMarker));
            var manifest = inst.Manifest;
            var hasStagingUpdate = Directory.Exists(Path.Combine(userPluginsDirectory, manifest.Id + PluginPackageScanner.StagingSuffix));

            list.Add(new AdminPluginItemDto
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Version = manifest.Version,
                Description = manifest.Description,
                Status = inst.Status,
                IsEnabled = inst.IsEnabled,
                IsBundled = inst.IsBundled,
                IsPendingDelete = isPendingDelete,
                HasStagingUpdate = hasStagingUpdate,
                FaultReason = inst.FaultReason,
                ConfigSchema = inst.Descriptor.ConfigSchema
            });
        }
        return new AdminPluginListResponse { Plugins = list };
    }

    public Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId) =>
        WithLifecycleAsync(() => DisablePluginCoreAsync(pluginId));

    private async Task<PluginLifecycleResponse> DisablePluginCoreAsync(string pluginId)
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
            if (instance.Status == "Faulted" && !instance.IsPendingDelete)
            {
                SavePluginEnabledState(instance.Manifest.Id, enabled: false);
            }
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = instance.Status,
                IsEnabled = false,
                Message = "插件已处于禁用状态。"
            };
        }

        SavePluginEnabledState(instance.Manifest.Id, enabled: false);
        instance.Status = "Disabled";
        await StopPluginAsync(instance, CancellationToken.None);
        _stateHub.NotifyCatalogChanged(instance.Manifest.Id);

        return new PluginLifecycleResponse
        {
            PluginId = pluginId,
            Status = instance.Status,
            IsEnabled = false,
            Message = instance.FaultReason ?? $"插件 '{pluginId}' 已成功禁用。"
        };
    }

    public Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId) =>
        WithLifecycleAsync(() => EnablePluginCoreAsync(pluginId));

    private async Task<PluginLifecycleResponse> EnablePluginCoreAsync(string pluginId)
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

        if (instance.IsPendingDelete)
        {
            return new PluginLifecycleResponse
            {
                PluginId = pluginId,
                Status = "Disabled",
                IsEnabled = false,
                Message = "插件正在等待卸载，不能启用。"
            };
        }

        try
        {
            if (instance.Plugin == null)
            {
                var manifest = PluginPackageScanner.ReadManifest(Path.Combine(instance.PluginDir, "plugin.json"));
                if (!string.Equals(manifest.Id, instance.Manifest.Id, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The package directory name must match the manifest id.");
                }
                instance = await LoadPluginCoreAsync(instance.PluginDir, manifest, isDisabled: false, instance.IsBundled, CancellationToken.None);
            }
            else
            {
                await StartPluginInstanceAsync(instance, CancellationToken.None);
            }
            SavePluginEnabledState(instance.Manifest.Id, enabled: true);
        }
        catch (Exception ex)
        {
            await StopPluginAsync(instance, CancellationToken.None);
            _plugins[instance.Manifest.Id] = instance;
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

        _stateHub.NotifyCatalogChanged(instance.Manifest.Id);

        return new PluginLifecycleResponse
        {
            PluginId = pluginId,
            Status = "Ready",
            IsEnabled = true,
            Message = $"插件 '{pluginId}' 已成功启用。"
        };
    }

    private void SavePluginEnabledState(string pluginId, bool enabled) =>
        HostConfigFile.Update(GetHostConfigPath(), config =>
        {
            if (enabled)
            {
                config.DisabledPlugins.RemoveAll(id => string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase));
            }
            else if (!config.DisabledPlugins.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
            {
                config.DisabledPlugins.Add(pluginId);
            }
        });

    public Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId) =>
        WithLifecycleAsync(() => UninstallPluginCoreAsync(pluginId));

    private async Task<PluginUninstallResponse> UninstallPluginCoreAsync(string pluginId)
    {
        var validId = IsAllowedPluginId(pluginId);
        var targetPluginDir = validId ? Path.Combine(GetPluginsDirectory(), pluginId) : null;
        var instance = validId ? GetPlugin(pluginId) : null;
        if (instance == null && !Directory.Exists(targetPluginDir))
        {
            return new PluginUninstallResponse
            {
                PluginId = pluginId,
                Success = false,
                RestartRequired = false,
                Message = $"Plugin '{pluginId}' not found."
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

        var pluginDir = instance?.PluginDir ?? targetPluginDir!;
        if (instance?.Plugin == null)
        {
            PluginPackageScanner.DeleteDirectoryRobust(pluginDir + PluginPackageScanner.StagingSuffix);
            PluginPackageScanner.DeleteDirectoryRobust(pluginDir);
            _plugins.TryRemove(pluginId, out _);
            _stateHub.NotifyCatalogChanged(pluginId);
            return new PluginUninstallResponse
            {
                PluginId = pluginId,
                Success = true,
                RestartRequired = false,
                Message = "插件已卸载。"
            };
        }

        // Persist the operation before changing the live instance. The restart will
        // remove the folder (and any older queued update) without touching config.
        AtomicWriteFile(Path.Combine(pluginDir, PluginPackageScanner.PendingDeleteMarker), DateTime.UtcNow.ToString("O"));
        instance.IsPendingDelete = true;
        instance.Status = "Disabled";
        await StopPluginAsync(instance, CancellationToken.None);
        _stateHub.NotifyCatalogChanged(pluginId);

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

        response.Plugins.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id));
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
        if (!string.IsNullOrWhiteSpace(pluginId) && _plugins.TryGetValue(pluginId, out var instance) && instance.IsEnabled)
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
        cancellationToken.ThrowIfCancellationRequested();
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

        PersistPluginConfig(instance.Manifest.Id, configJson);

        return Task.CompletedTask;
    }

    private void PersistPluginConfig(string pluginId, string configJson)
    {
        lock (_configLock)
        {
            AtomicWriteFile(GetPluginConfigPath(pluginId), configJson);
            _configs[pluginId] = configJson;
        }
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
        lock (_configLock)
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
    }

    public Task<(bool Success, string? ErrorMessage, int StatusCode)> UpdatePluginConfigAsync(
        string pluginId, string configJson, CancellationToken cancellationToken = default) =>
        WithLifecycleAsync(() => UpdatePluginConfigCoreAsync(pluginId, configJson, cancellationToken), cancellationToken);

    private async Task<(bool Success, string? ErrorMessage, int StatusCode)> UpdatePluginConfigCoreAsync(
        string pluginId,
        string configJson,
        CancellationToken cancellationToken = default)
    {
        if (!_plugins.TryGetValue(pluginId, out var instance))
        {
            return (false, $"Plugin '{pluginId}' not found.", StatusCodes.Status404NotFound);
        }

        var validationError = ValidateJsonSchema(instance.Descriptor.ConfigSchema, configJson);
        if (validationError != null)
        {
            return (false, validationError, StatusCodes.Status400BadRequest);
        }

        if (!instance.TryBeginCommand(allowConcurrent: false, out var enabled, requireEnabled: false))
        {
            return (false, "插件正在执行命令。", StatusCodes.Status409Conflict);
        }

        try
        {
            // Persist desired configuration before the hook so all reads agree.
            PersistPluginConfig(instance.Manifest.Id, configJson);
            if (enabled)
            {
                try
                {
                    await instance.Plugin.OnConfigChangedAsync(configJson, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while notifying OnConfigChangedAsync for plugin '{PluginId}'", pluginId);
                    return (false, "配置已保存，但插件未能即时应用。", StatusCodes.Status500InternalServerError);
                }
            }
        }
        finally
        {
            instance.EndCommand(allowConcurrent: false);
        }

        return (true, null, StatusCodes.Status200OK);
    }

    private static string? ValidateJsonSchema(string? schemaJson, string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (string.IsNullOrWhiteSpace(schemaJson)) return null;
            var schema = JsonSchema.FromText(schemaJson);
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
        const long maxExpandedBytes = 256L * 1024 * 1024;
        var scanDir = GetPluginsDirectory();
        var tempDir = Path.Combine(scanDir, ".import-" + Guid.NewGuid().ToString("N"));
        var extractedDir = Path.Combine(tempDir, "package");
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var buffered = zipStream.CanSeek ? null : new FileStream(
                Path.Combine(tempDir, "upload.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 81920, options: FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            if (buffered != null)
            {
                await zipStream.CopyToAsync(buffered, cancellationToken);
                buffered.Position = 0;
            }

            using (var archive = new ZipArchive(buffered ?? zipStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                var remaining = maxExpandedBytes;
                foreach (var entry in archive.Entries)
                {
                    if (entry.Length > remaining)
                    {
                        throw new InvalidDataException("Plugin package exceeds the extraction size limit.");
                    }
                    remaining -= entry.Length;
                }
                cancellationToken.ThrowIfCancellationRequested();
                archive.ExtractToDirectory(extractedDir);
            }

            var pluginRootDir = extractedDir;
            var manifestPath = Path.Combine(pluginRootDir, "plugin.json");
            if (!File.Exists(manifestPath))
            {
                var candidates = Directory.EnumerateDirectories(extractedDir)
                    .Where(dir => File.Exists(Path.Combine(dir, "plugin.json"))).Take(2).ToArray();
                if (candidates.Length != 1)
                {
                    throw new InvalidDataException("Plugin package must contain exactly one plugin.json.");
                }
                pluginRootDir = candidates[0];
                manifestPath = Path.Combine(pluginRootDir, "plugin.json");
            }

            PluginManifest manifest;
            try
            {
                manifest = PluginPackageScanner.ReadManifest(manifestPath);
                if (!IsAllowedPluginId(manifest.Id))
                {
                    throw new InvalidDataException("Plugin id is not allowed in this directory.");
                }
                var entryAssemblyPath = PluginPackageScanner.ValidatePackage(pluginRootDir, manifest);
                _ = AssemblyName.GetAssemblyName(entryAssemblyPath);
                if (File.Exists(Path.Combine(pluginRootDir, PluginPackageScanner.PendingDeleteMarker)))
                {
                    throw new InvalidDataException("Plugin package contains a reserved maintenance marker.");
                }
            }
            catch (Exception ex) when (ex is JsonException or FileNotFoundException or BadImageFormatException)
            {
                throw new InvalidDataException("Invalid plugin package: " + ex.Message, ex);
            }

            return await WithLifecycleAsync(async () =>
            {
                var existing = GetPlugin(manifest.Id);
                var targetPluginDir = existing is { IsBundled: false } ? existing.PluginDir : Path.Combine(scanDir, manifest.Id);
                if (existing?.IsPendingDelete == true ||
                    File.Exists(Path.Combine(targetPluginDir, PluginPackageScanner.PendingDeleteMarker)))
                {
                    throw new InvalidDataException("插件正在等待卸载，请在后台服务重启后重新导入。");
                }

                if (existing != null || Directory.Exists(targetPluginDir))
                {
                    var stagingDir = targetPluginDir + PluginPackageScanner.StagingSuffix;
                    var previousStage = Path.Combine(tempDir, "previous");
                    var hadPreviousStage = Directory.Exists(stagingDir);
                    if (hadPreviousStage)
                    {
                        Directory.Move(stagingDir, previousStage);
                    }
                    try
                    {
                        Directory.Move(pluginRootDir, stagingDir);
                    }
                    catch when (hadPreviousStage)
                    {
                        Directory.Move(previousStage, stagingDir);
                        throw;
                    }
                    if (existing != null) existing.HasStagingUpdate = true;
                    _stateHub.NotifyCatalogChanged(manifest.Id);
                    _restartCoordinator?.ScheduleRestart($"Plugin '{manifest.Id}' staged for update");
                    return new PluginImportResponse
                    {
                        PluginId = manifest.Id,
                        Success = true,
                        RestartRequired = true,
                        Message = "插件更新已暂存，需重启后台服务后生效。"
                    };
                }

                Directory.Move(pluginRootDir, targetPluginDir);
                var isDisabled = LoadHostConfig().DisabledPlugins.Contains(manifest.Id, StringComparer.OrdinalIgnoreCase);
                try
                {
                    // Once installed, activation is independent of the upload client.
                    await LoadPluginCoreAsync(targetPluginDir, manifest, isDisabled, isBundled: false, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to activate imported plugin '{PluginId}'", manifest.Id);
                    RecordLoadFailure(targetPluginDir, manifest, isBundled: false, ex);
                    _stateHub.NotifyCatalogChanged(manifest.Id);
                    throw new InvalidDataException("插件包已导入，但无法加载：" + ex.Message, ex);
                }
                _stateHub.NotifyCatalogChanged(manifest.Id);

                return new PluginImportResponse
                {
                    PluginId = manifest.Id,
                    Success = true,
                    RestartRequired = false,
                    Message = isDisabled ? "插件已导入，并保留此前的禁用设置。" : "插件导入并激活成功。"
                };
            }, cancellationToken);
        }
        finally
        {
            try
            {
                PluginPackageScanner.DeleteDirectoryRobust(tempDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not remove plugin import directory '{Path}'", tempDir);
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
