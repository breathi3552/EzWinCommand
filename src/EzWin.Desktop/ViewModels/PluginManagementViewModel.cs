using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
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
            }
            else
            {
                await _client.DisablePluginAsync(pluginId);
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
        IsLoading = true;
        try
        {
            var res = await _client.UninstallPluginAsync(pluginId);
            StatusMessage = res.RestartRequired
                ? $"Plugin '{pluginId}' marked for deletion. It will be removed when EzWinCommand restarts."
                : $"Plugin '{pluginId}' uninstalled.";

            if (res.RestartRequired && _waitForHostRestartAsync != null)
            {
                StatusMessage = $"Plugin '{pluginId}' marked for deletion. Waiting for host to restart...";
                try
                {
                    await _waitForHostRestartAsync(CancellationToken.None);
                    StatusMessage = $"Plugin '{pluginId}' uninstalled and host restarted.";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Host restart wait failed: {ex.Message}";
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
                    ? $"Plugin '{res.PluginId}' staged for update. Restarts required."
                    : $"Plugin '{res.PluginId}' imported and ready.")
                : $"Import failed: {res.Message}";

            if (res.Success && res.RestartRequired && _waitForHostRestartAsync != null)
            {
                StatusMessage = $"Plugin '{res.PluginId}' staged for update. Waiting for host to restart...";
                try
                {
                    await _waitForHostRestartAsync(CancellationToken.None);
                    StatusMessage = $"Plugin '{res.PluginId}' updated and host restarted.";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Host restart wait failed: {ex.Message}";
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
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load config: {ex.Message}";
        }
    }

    public async Task SavePluginConfigAsync(string pluginId, string configJson)
    {
        IsLoading = true;
        try
        {
            var success = await _client.UpdatePluginConfigAsync(pluginId, configJson);
            StatusMessage = success ? "Configuration saved." : "Failed to save configuration.";
            if (success)
            {
                CurrentConfigJson = configJson;
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void OpenPluginsDirectory()
    {
        var targetDir = FindPluginsDirectory();
        _fsLauncher.OpenDirectory(targetDir);
    }

    private static string FindPluginsDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "plugins"),
            Path.Combine(baseDir, "..", "plugins"),
            Path.Combine(baseDir, "artifacts", "dev-plugins")
        };

        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (Directory.Exists(full)) return full;
        }

        var current = new DirectoryInfo(baseDir);
        while (current != null)
        {
            var dev = Path.Combine(current.FullName, "artifacts", "dev-plugins");
            if (Directory.Exists(dev)) return dev;
            current = current.Parent;
        }

        return Path.Combine(baseDir, "plugins");
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
