using System.ComponentModel;
using System.Runtime.CompilerServices;
using EzWin.Desktop.Clients;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class SystemSettingsViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private bool _isLoading;
    private bool _isStartupEnabled;
    private string? _executablePath;
    private bool _tcpFirewallConfigured;
    private bool _mdnsFirewallConfigured;
    private int _port = 8080;
    private bool _requiresElevation;
    private string? _statusMessage;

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

    public SystemSettingsViewModel(IEzWinHostClient client)
    {
        _client = client;
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var startupTask = _client.GetStartupStatusAsync();
            var firewallTask = _client.GetFirewallStatusAsync(Port);

            await Task.WhenAll(startupTask, firewallTask);

            var startup = startupTask.Result;
            IsStartupEnabled = startup.IsEnabled;
            ExecutablePath = startup.ExecutablePath;

            var firewall = firewallTask.Result;
            TcpFirewallConfigured = firewall.TcpRuleConfigured;
            MdnsFirewallConfigured = firewall.MdnsRuleConfigured;
            Port = firewall.Port;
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
            StatusMessage = enable ? "Windows startup entry registered." : "Windows startup entry removed.";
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
                StatusMessage = "Firewall rules configured successfully (TCP & mDNS UDP 5353, Private/LocalSubnet).";
            }
            else if (elevationNeeded)
            {
                StatusMessage = "Administrator elevation required to configure Windows Firewall rules. Please run as administrator or add rules manually.";
            }
            else
            {
                StatusMessage = "Firewall configuration finished with errors: " + string.Join("; ", res.Results.Select(r => r.Message));
            }

            await InitializeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
