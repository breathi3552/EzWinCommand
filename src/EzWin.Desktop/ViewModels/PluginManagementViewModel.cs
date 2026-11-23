using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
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

    public ObservableCollection<AdminPluginItemDto> Plugins { get; } = new();

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public AdminPluginItemDto? SelectedPlugin
    {
        get => _selectedPlugin;
        set { _selectedPlugin = value; OnPropertyChanged(); }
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
        foreach (var f in fields)
        {
            f.PropertyChanged += (_, _) =>
            {
                _currentConfigJson = ConfigSchemaFormBuilder.FormToJson(ConfigFields);
                OnPropertyChanged(nameof(CurrentConfigJson));
            };
            ConfigFields.Add(f);
        }
        ConfigSchemaFormBuilder.PopulateFormFromJson(ConfigFields, CurrentConfigJson);
    }

    public void SyncJsonToForm()
    {
        ConfigSchemaFormBuilder.PopulateFormFromJson(ConfigFields, CurrentConfigJson);
    }

    public void SyncFormToJson()
    {
        CurrentConfigJson = ConfigSchemaFormBuilder.FormToJson(ConfigFields);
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
                await supervisor.EnsureHostRunningAsync(ct: ct);
                return true;
            };
        }
    }

    public Task RefreshAsync() => InitializeAsync();

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var res = await _client.GetAdminPluginsAsync();
            Plugins.Clear();
            foreach (var p in res.Plugins)
            {
                Plugins.Add(p);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task TogglePluginEnableAsync(string pluginId, bool enable)
    {
        IsLoading = true;
        try
        {
            if (enable)
            {
                await _client.EnablePluginAsync(pluginId);
                StatusMessage = $"插件【{pluginId}】已启用。";
            }
            else
            {
                await _client.DisablePluginAsync(pluginId);
                StatusMessage = $"插件【{pluginId}】已禁用。";
            }
            await InitializeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task UninstallPluginAsync(string pluginId)
    {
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
            StatusMessage = res.RestartRequired
                ? $"插件【{pluginId}】已标记删除，重启服务后将彻底清理。"
                : $"插件【{pluginId}】已成功卸载。";

            if (res.RestartRequired && _waitForHostRestartAsync != null)
            {
                StatusMessage = $"插件【{pluginId}】已标记删除，正在等待后台服务重启...";
                try
                {
                    await _waitForHostRestartAsync(CancellationToken.None);
                    StatusMessage = $"插件【{pluginId}】已卸载，后台服务重启完成。";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"等待后台服务重启失败：{ex.Message}";
                }
            }

            await RefreshAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> ImportPluginAsync(Stream stream, string fileName)
    {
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
                    await _waitForHostRestartAsync(CancellationToken.None);
                    StatusMessage = $"插件【{res.PluginId}】更新完成，后台服务重启就绪。";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"等待后台服务重启失败：{ex.Message}";
                }
            }

            await RefreshAsync();
            return res.Success;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task LoadPluginConfigAsync(string pluginId)
    {
        try
        {
            CurrentConfigJson = await _client.GetPluginConfigJsonAsync(pluginId);
            RebuildConfigForm();
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载插件配置失败：{ex.Message}";
        }
    }

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public void ApplyDefaultConfigTemplate()
    {
        CurrentConfigJson = ConfigSchemaFormBuilder.BuildDefaultJson(SelectedPlugin?.ConfigSchema);
        RebuildConfigForm();
        StatusMessage = "已基于插件配置规范生成默认配置，点击【保存配置】生效。";
    }

    public async Task<bool> SavePluginConfigAsync(string pluginId, string configJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(configJson);
        }
        catch (JsonException ex)
        {
            StatusMessage = $"JSON 格式校验失败：{ex.Message}";
            return false;
        }

        IsLoading = true;
        try
        {
            var success = await _client.UpdatePluginConfigAsync(pluginId, configJson);
            StatusMessage = success ? "配置已成功保存并生效。" : "保存配置失败。";
            if (success)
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

    public void OpenPluginsDirectory()
    {
        string? targetDir = null;
        try
        {
            var settings = _client.GetSystemSettingsAsync().GetAwaiter().GetResult();
            if (!string.IsNullOrWhiteSpace(settings?.PluginsDirectory))
            {
                targetDir = settings.PluginsDirectory;
            }
        }
        catch
        {
            // Fallback to local discovery
        }

        if (string.IsNullOrWhiteSpace(targetDir))
        {
            targetDir = ResolveDefaultPluginsDirectory();
        }

        if (!Directory.Exists(targetDir))
        {
            try
            {
                Directory.CreateDirectory(targetDir);
            }
            catch { }
        }

        _fsLauncher.OpenDirectory(targetDir);
    }

    public static string ResolvePluginsDirectory(string? overrideBaseDir = null)
    {
        return HostEndpointResolver.ResolvePluginsDirectory(null, overrideBaseDir);
    }

    private static string ResolveDefaultPluginsDirectory()
    {
        return ResolvePluginsDirectory();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
