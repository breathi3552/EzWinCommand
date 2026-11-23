using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class SystemSettingsViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private readonly IFileSystemLauncher _fsLauncher;
    private bool _isLoading;
    private bool _isStartupEnabled;
    private string? _executablePath;
    private bool _tcpFirewallConfigured;
    private bool _mdnsFirewallConfigured;
    private int _port = 8080;
    private int _configuredPort = 8080;
    private string _dataDirectory = string.Empty;
    private string _pluginsDirectory = string.Empty;
    private string _logFilePath = string.Empty;
    private bool _isPortable;
    private bool _requiresRestart;
    private string _logsContent = string.Empty;
    private bool _requiresElevation;
    private string? _statusMessage;

    public Func<Task>? OnHostRestartedAsync { get; set; }

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public bool IsStartupEnabled
    {
        get => _isStartupEnabled;
        set { _isStartupEnabled = value; OnPropertyChanged(); }
    }

    public string? ExecutablePath
    {
        get => _executablePath;
        set { _executablePath = value; OnPropertyChanged(); }
    }

    public bool TcpFirewallConfigured
    {
        get => _tcpFirewallConfigured;
        set { _tcpFirewallConfigured = value; OnPropertyChanged(); }
    }

    public bool MdnsFirewallConfigured
    {
        get => _mdnsFirewallConfigured;
        set { _mdnsFirewallConfigured = value; OnPropertyChanged(); }
    }

    public int Port
    {
        get => _port;
        set { _port = value; OnPropertyChanged(); }
    }

    public int ConfiguredPort
    {
        get => _configuredPort;
        set { _configuredPort = value; OnPropertyChanged(); }
    }

    public string DataDirectory
    {
        get => _dataDirectory;
        set { _dataDirectory = value; OnPropertyChanged(); }
    }

    public string PluginsDirectory
    {
        get => _pluginsDirectory;
        set { _pluginsDirectory = value; OnPropertyChanged(); }
    }

    public string LogFilePath
    {
        get => _logFilePath;
        set { _logFilePath = value; OnPropertyChanged(); }
    }

    public bool IsPortable
    {
        get => _isPortable;
        set { _isPortable = value; OnPropertyChanged(); }
    }

    public bool RequiresRestart
    {
        get => _requiresRestart;
        set { _requiresRestart = value; OnPropertyChanged(); }
    }

    public string LogsContent
    {
        get => _logsContent;
        set { _logsContent = value; OnPropertyChanged(); }
    }

    public bool RequiresElevation
    {
        get => _requiresElevation;
        set { _requiresElevation = value; OnPropertyChanged(); }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public SystemSettingsViewModel(IEzWinHostClient client, IFileSystemLauncher? fsLauncher = null)
    {
        _client = client;
        _fsLauncher = fsLauncher ?? new DefaultFileSystemLauncher();
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var startupTask = _client.GetStartupStatusAsync();
            var firewallTask = _client.GetFirewallStatusAsync(Port);
            var settingsTask = _client.GetSystemSettingsAsync();
            var logsTask = _client.GetSystemLogsAsync(200);

            await Task.WhenAll(startupTask, firewallTask, settingsTask, logsTask);

            var startup = startupTask.Result;
            IsStartupEnabled = startup.IsEnabled;
            ExecutablePath = startup.ExecutablePath;

            var firewall = firewallTask.Result;
            TcpFirewallConfigured = firewall.TcpRuleConfigured;
            MdnsFirewallConfigured = firewall.MdnsRuleConfigured;
            Port = firewall.Port;

            var settings = settingsTask.Result;
            if (settings != null)
            {
                ConfiguredPort = settings.ConfiguredPort;
                DataDirectory = settings.DataDirectory;
                PluginsDirectory = settings.PluginsDirectory;
                LogFilePath = settings.LogFilePath;
                IsPortable = settings.IsPortable;
                RequiresRestart = settings.RequiresRestart;
            }

            var logs = logsTask.Result;
            if (logs?.Lines != null)
            {
                LogsContent = string.Join(Environment.NewLine, logs.Lines);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载系统设置失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SetStartupAsync(bool enable)
    {
        IsLoading = true;
        try
        {
            var res = await _client.SetStartupStatusAsync(enable);
            IsStartupEnabled = res.IsEnabled;
            ExecutablePath = res.ExecutablePath;
            StatusMessage = enable ? "开机自启已成功注册 (HKCU Run)。" : "开机自启注册项已移除。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"设置开机自启失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task ConfigureFirewallAsync()
    {
        IsLoading = true;
        try
        {
            var res = await _client.ConfigureFirewallAsync(new FirewallConfigureRequest
            {
                Port = Port,
                ConfigureTcp = true,
                ConfigureMdns = true
            });

            var elevationNeeded = res.Results.Any(r => r.RequiresElevation);
            RequiresElevation = elevationNeeded;

            if (res.AllSucceeded)
            {
                StatusMessage = "防火墙规则配置成功 (HTTP TCP 与 mDNS UDP 5353，限私有与本地子网)。";
            }
            else if (elevationNeeded)
            {
                StatusMessage = "配置 Windows 防火墙规则需要管理员权限，请点击下方的【申请管理员权限配置 (UAC)】按钮。";
            }
            else
            {
                StatusMessage = "防火墙规则配置未完全成功: " + string.Join("; ", res.Results.Select(r => r.Message));
            }

            await InitializeAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"配置防火墙失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task ConfigureFirewallWithUacAsync()
    {
        IsLoading = true;
        try
        {
            var targetPort = Port;
            var tcpRuleName = $"EzWinCommand Host (TCP {targetPort})";
            var mdnsRuleName = "EzWinCommand mDNS (UDP 5353)";

            // 严格使用系统原生 cmd.exe 调度 netsh，禁止依赖 powershell.exe
            var script = $"netsh advfirewall firewall add rule name=\"{tcpRuleName}\" dir=in action=allow protocol=TCP localport={targetPort} profile=private,domain remoteip=localsubnet & " +
                         $"netsh advfirewall firewall add rule name=\"{mdnsRuleName}\" dir=in action=allow protocol=UDP localport=5353 profile=private,domain remoteip=localsubnet";

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {script}",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            var proc = Process.Start(psi);
            if (proc != null)
            {
                await proc.WaitForExitAsync();
            }

            RequiresElevation = false;
            StatusMessage = "已通过管理员权限配置防火墙规则，正在刷新状态...";
            await InitializeAsync();
        }
        catch (Win32Exception winEx) when (winEx.NativeErrorCode == 1223)
        {
            StatusMessage = "已取消管理员权限授予。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"申请管理员权限配置防火墙失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> UpdatePortSettingsAsync(int newPort)
    {
        if (newPort is < 1 or > 65535)
        {
            StatusMessage = "端口号必须在 1 到 65535 之间。";
            return false;
        }

        IsLoading = true;
        try
        {
            var res = await _client.UpdateSystemSettingsAsync(new UpdateSystemSettingsRequest
            {
                Port = newPort
            });

            ConfiguredPort = res.ConfiguredPort;
            RequiresRestart = res.RequiresRestart;
            StatusMessage = res.RequiresRestart
                ? $"端口已更新为 {newPort}，需重启后台服务后生效。"
                : $"当前运行端口已为 {newPort}。";
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"更新端口失败：{ex.Message}";
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RestartHostAndReconnectAsync()
    {
        IsLoading = true;
        StatusMessage = "正在请求后台服务重启...";
        try
        {
            await _client.RestartHostAsync("用户在桌面端设置中请求重启服务");
            await Task.Delay(1500);

            if (OnHostRestartedAsync != null)
            {
                await OnHostRestartedAsync();
            }
            StatusMessage = "后台服务已重启并重新连接就绪。";
            await InitializeAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"重启服务失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RefreshLogsAsync()
    {
        try
        {
            var res = await _client.GetSystemLogsAsync(200);
            if (res?.Lines != null)
            {
                LogsContent = string.Join(Environment.NewLine, res.Lines);
            }
            StatusMessage = $"已刷新最新日志（共 {res?.TotalCount ?? 0} 行）。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"获取系统日志失败：{ex.Message}";
        }
    }

    public void OpenLogsDirectory()
    {
        var dir = !string.IsNullOrWhiteSpace(LogFilePath) ? Path.GetDirectoryName(LogFilePath) : null;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            dir = !string.IsNullOrWhiteSpace(DataDirectory) ? Path.Combine(DataDirectory, "logs") : null;
        }

        if (!string.IsNullOrWhiteSpace(dir))
        {
            _fsLauncher.OpenDirectory(dir);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
