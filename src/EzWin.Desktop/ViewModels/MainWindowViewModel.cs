using System.ComponentModel;
using System.Runtime.CompilerServices;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;

namespace EzWin.Desktop.ViewModels;

public enum DesktopNavigationPage
{
    Dashboard,
    Plugins,
    Pairing,
    Settings
}

public class MainWindowViewModel : INotifyPropertyChanged
{
    private readonly HostProcessSupervisor? _supervisor;
    private DesktopNavigationPage _currentPage = DesktopNavigationPage.Dashboard;
    private bool _isConnecting;
    private bool _isConnected;
    private string _connectionStatusText = "Disconnected";

    public ControlDashboardViewModel Dashboard { get; }
    public PluginManagementViewModel Plugins { get; }
    public DevicePairingViewModel Pairing { get; }
    public SystemSettingsViewModel Settings { get; }

    public bool IsConnecting
    {
        get => _isConnecting;
        private set { _isConnecting = value; OnPropertyChanged(); }
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set { _isConnected = value; OnPropertyChanged(); }
    }

    public string ConnectionStatusText
    {
        get => _connectionStatusText;
        private set { _connectionStatusText = value; OnPropertyChanged(); }
    }

    public DesktopNavigationPage CurrentPage
    {
        get => _currentPage;
        set { _currentPage = value; OnPropertyChanged(); }
    }

    public MainWindowViewModel(IEzWinHostClient client, HostProcessSupervisor? supervisor = null)
    {
        _supervisor = supervisor;
        Dashboard = new ControlDashboardViewModel(client);
        Plugins = new PluginManagementViewModel(client, supervisor: supervisor);
        Pairing = new DevicePairingViewModel(client);
        Settings = new SystemSettingsViewModel(client);
    }

    public async Task InitializeAsync()
    {
        IsConnecting = true;
        ConnectionStatusText = "Connecting to Host...";

        try
        {
            if (_supervisor != null)
            {
                await _supervisor.EnsureHostRunningAsync();
            }

            await Dashboard.InitializeAsync();
            IsConnected = true;
            IsConnecting = false;
            ConnectionStatusText = "Connected (127.0.0.1:8080)";
        }
        catch (Exception ex)
        {
            IsConnected = false;
            IsConnecting = false;
            ConnectionStatusText = $"Offline: {ex.Message}";
        }
    }

    public Task ReconnectAsync() => InitializeAsync();

    public async Task NavigateToAsync(DesktopNavigationPage page)
    {
        CurrentPage = page;
        switch (page)
        {
            case DesktopNavigationPage.Dashboard:
                await Dashboard.InitializeAsync();
                break;
            case DesktopNavigationPage.Plugins:
                await Plugins.InitializeAsync();
                break;
            case DesktopNavigationPage.Pairing:
                await Pairing.InitializeAsync();
                break;
            case DesktopNavigationPage.Settings:
                await Settings.InitializeAsync();
                break;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
