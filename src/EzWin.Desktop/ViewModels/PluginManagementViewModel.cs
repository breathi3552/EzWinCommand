using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public interface IFileSystemLauncher
{
    bool OpenDirectory(string directoryPath);
}

public class DefaultFileSystemLauncher : IFileSystemLauncher
{
    public bool OpenDirectory(string directoryPath)
    {
        try
        {
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            var psi = new ProcessStartInfo
            {
                FileName = directoryPath,
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public class PluginManagementViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private readonly IFileSystemLauncher _fsLauncher;
    private readonly Func<CancellationToken, Task<bool>>? _waitForHostRestartAsync;
    private bool _isLoading;
    private AdminPluginItemDto? _selectedPlugin;
    private string _currentConfigJson = "{}";
    private string? _statusMessage;
    private int _listVersion;
    private int _configLoadVersion;
    private bool _configIsReady;

    public bool ConfigIsReady
    {
        get => _configIsReady;
        private set { _configIsReady = value; OnPropertyChanged(); }
    }

    public ObservableCollection<AdminPluginItemDto> Plugins { get; } = new();

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public AdminPluginItemDto? SelectedPlugin
    {
        get => _selectedPlugin;
        set
        {
            if (ReferenceEquals(_selectedPlugin, value)) return;
            if (_selectedPlugin?.Id != value?.Id)
            {
                _configLoadVersion++;
                ConfigIsReady = false;
            }
            _selectedPlugin = value;
            OnPropertyChanged();
        }
    }

    public string CurrentConfigJson
    {
        get => _currentConfigJson;
        set { _currentConfigJson = value; OnPropertyChanged(); }
    }

    public ObservableCollection<ConfigFieldViewModel> ConfigFields { get; } = new();

    public void RebuildConfigForm()
    {
        ConfigFields.Clear();
        var fields = ConfigSchemaFormBuilder.BuildForm(SelectedPlugin?.ConfigSchema);
        ConfigSchemaFormBuilder.PopulateFormFromJson(fields, CurrentConfigJson);
        foreach (var field in fields)
            ConfigFields.Add(field);
        OnPropertyChanged(nameof(ConfigFields));
    }

    public bool SyncJsonToForm()
    {
        if (!ValidateConfigJson(CurrentConfigJson)) return false;
        RebuildConfigForm();
        return true;
    }

    public void SyncFormToJson()
    {
        CurrentConfigJson = ConfigSchemaFormBuilder.FormToJson(ConfigFields, CurrentConfigJson);
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public PluginManagementViewModel(
        IEzWinHostClient client,
        IFileSystemLauncher? fsLauncher = null,
        Func<CancellationToken, Task<bool>>? waitForHostRestartAsync = null,
        HostProcessSupervisor? supervisor = null)
    {
        _client = client;
        _fsLauncher = fsLauncher ?? new DefaultFileSystemLauncher();
        if (waitForHostRestartAsync != null)
        {
            _waitForHostRestartAsync = waitForHostRestartAsync;
        }
        else if (supervisor != null)
        {
            _waitForHostRestartAsync = async ct =>
            {
                await WaitForRestartAsync(ct);
                await supervisor.EnsureHostRunningAsync(ct: ct);
                _client.UpdateBaseAddress(HostEndpointResolver.ResolveBaseAddress());
                return true;
            };
        }
    }

    public Task RefreshAsync() => InitializeAsync();

    public async Task InitializeAsync()
    {
        try { await ReadPluginListAsync(); }
        catch (Exception ex) { StatusMessage = $"加载插件列表失败：{ex.Message}"; }
    }

    private async Task ReadPluginListAsync()
    {
        var version = ++_listVersion;
        var res = await _client.GetAdminPluginsAsync();
        if (version != _listVersion) return;
        if (SelectedPlugin is { } selected)
            SelectedPlugin = res.Plugins.FirstOrDefault(p => p.Id == selected.Id);
        Plugins.Clear();
        foreach (var plugin in res.Plugins)
            Plugins.Add(plugin);
    }

    private async Task WaitForRestartAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                if (!(await _client.GetRestartStatusAsync(ct)).IsRestartScheduled) return;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == null) { return; }
            await Task.Delay(100, ct);
        }
    }

    public async Task TogglePluginEnableAsync(string pluginId, bool enable)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var result = enable ? await _client.EnablePluginAsync(pluginId) : await _client.DisablePluginAsync(pluginId);
            StatusMessage = result.IsEnabled == enable && result.Status == (enable ? "Ready" : "Disabled")
                ? $"插件【{pluginId}】已{(enable ? "启用" : "禁用")}。"
                : $"无法{(enable ? "启用" : "禁用")}插件【{pluginId}】：{result.Message ?? result.Status}";
            await ReadPluginListAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"设置插件状态失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task UninstallPluginAsync(string pluginId)
    {
        if (IsLoading) return;
        var target = Plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (target != null && target.IsBundled)
        {
            StatusMessage = $"系统内置插件【{pluginId}】不允许卸载。";
            return;
        }
        IsLoading = true;
        try
        {
            var res = await _client.UninstallPluginAsync(pluginId);
            if (!res.Success)
            {
                StatusMessage = $"卸载插件失败：{res.Message}";
                return;
            }
            StatusMessage = res.RestartRequired
                ? $"插件【{pluginId}】已标记删除，重启服务后将彻底清理。"
                : $"插件【{pluginId}】已成功卸载。";

            if (res.RestartRequired && _waitForHostRestartAsync != null)
            {
                StatusMessage = $"插件【{pluginId}】已标记删除，正在等待后台服务重启...";
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    if (await _waitForHostRestartAsync(timeout.Token))
                        StatusMessage = $"插件【{pluginId}】已卸载，后台服务重启完成。";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"等待后台服务重启失败：{ex.Message}";
                }
            }

            await ReadPluginListAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"卸载插件失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> ImportPluginAsync(Stream stream, string fileName)
    {
        if (IsLoading) return false;
        IsLoading = true;
        try
        {
            var res = await _client.ImportPluginAsync(stream, fileName);
            StatusMessage = res.Success
                ? (res.RestartRequired
                    ? $"插件【{res.PluginId}】已暂存更新，将在服务重启后生效。"
                    : $"插件【{res.PluginId}】导入成功并已就绪。")
                : $"导入插件失败：{res.Message}";

            if (res.Success && res.RestartRequired && _waitForHostRestartAsync != null)
            {
                StatusMessage = $"插件【{res.PluginId}】已暂存更新，正在等待后台服务重启...";
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    if (await _waitForHostRestartAsync(timeout.Token))
                        StatusMessage = $"插件【{res.PluginId}】更新完成，后台服务重启就绪。";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"等待后台服务重启失败：{ex.Message}";
                }
            }

            await ReadPluginListAsync();
            return res.Success;
        }
        catch (Exception ex)
        {
            StatusMessage = $"导入插件失败：{ex.Message}";
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task LoadPluginConfigAsync(string pluginId)
    {
        var version = ++_configLoadVersion;
        ConfigIsReady = false;
        try
        {
            var config = await _client.GetPluginConfigJsonAsync(pluginId);
            if (version != _configLoadVersion) return;
            CurrentConfigJson = config;
            if (!SyncJsonToForm()) return;
            ConfigIsReady = true;
        }
        catch (Exception ex)
        {
            if (version == _configLoadVersion) StatusMessage = $"加载插件配置失败：{ex.Message}";
        }
    }


    public void ApplyDefaultConfigTemplate()
    {
        CurrentConfigJson = ConfigSchemaFormBuilder.BuildDefaultJson(SelectedPlugin?.ConfigSchema);
        RebuildConfigForm();
        StatusMessage = "已基于插件配置规范生成默认配置，点击【保存配置】生效。";
    }

    private bool ValidateConfigJson(string configJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(configJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return true;
            StatusMessage = "插件配置必须是一个 JSON 对象。";
            return false;
        }
        catch (JsonException ex)
        {
            StatusMessage = $"JSON 格式校验失败：{ex.Message}";
            return false;
        }
    }

    public async Task<bool> SavePluginConfigAsync(string pluginId, string configJson)
    {
        if (IsLoading || !ValidateConfigJson(configJson)) return false;
        var version = _configLoadVersion;

        IsLoading = true;
        try
        {
            var success = await _client.UpdatePluginConfigAsync(pluginId, configJson);
            StatusMessage = success ? "配置已成功保存并生效。" : "保存配置失败。";
            if (success && version == _configLoadVersion)
            {
                CurrentConfigJson = configJson;
                SyncJsonToForm();
            }
            return success;
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存配置异常：{ex.Message}";
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task OpenPluginsDirectoryAsync()
    {
        try
        {
            var settings = await _client.GetSystemSettingsAsync();
            var directory = string.IsNullOrWhiteSpace(settings.PluginsDirectory)
                ? ResolvePluginsDirectory() : settings.PluginsDirectory;
            if (!_fsLauncher.OpenDirectory(directory))
                StatusMessage = "无法打开插件目录。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"无法打开插件目录：{ex.Message}";
        }
    }

    public static string ResolvePluginsDirectory(string? overrideBaseDir = null)
    {
        return HostEndpointResolver.ResolvePluginsDirectory(null, overrideBaseDir);
    }


    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
