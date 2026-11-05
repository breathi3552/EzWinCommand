using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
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

public class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IEzWinHostClient _client;
    private readonly HostProcessSupervisor? _supervisor;
    private DesktopNavigationPage _currentPage = DesktopNavigationPage.Dashboard;
    private bool _isConnecting;
    private bool _isConnected;
    private string _connectionStatusText = "Disconnected";

    private CancellationTokenSource? _sseCts;
    private Task? _sseTask;

    public IEzWinHostClient Client => _client;
    public Task? SseTask => _sseTask;
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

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
        _client = client;
        _supervisor = supervisor;
        Dashboard = new ControlDashboardViewModel(client);
        Plugins = new PluginManagementViewModel(client, supervisor: supervisor);
        Pairing = new DevicePairingViewModel(client);
        Settings = new SystemSettingsViewModel(client);
    }

    public async Task InitializeAsync()
    {
        StopSseStream();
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

            StartSseStream();
        }
        catch (Exception ex)
        {
            IsConnected = false;
            IsConnecting = false;
            ConnectionStatusText = $"Offline: {ex.Message}";
        }
    }

    private void StartSseStream()
    {
        StopSseStream();
        _sseCts = new CancellationTokenSource();
        var token = _sseCts.Token;
        _sseTask = RunSseLoopAsync(token);
    }

    private void StopSseStream()
    {
        if (_sseCts != null)
        {
            try
            {
                _sseCts.Cancel();
                _sseCts.Dispose();
            }
            catch { }
            _sseCts = null;
        }
    }

    private async Task RunSseLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _client.StartEventStreamAsync(ProcessSseEventAsync, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                // Disconnected or network error
            }

            if (token.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(ReconnectDelay, token);
                await Dashboard.RefreshStateSnapshotAsync();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
            }
        }
    }

    public async Task ProcessSseEventAsync(string eventType, string dataJson)
    {
        if (string.Equals(eventType, "state.changed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(eventType, "state_changed", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var doc = JsonDocument.Parse(dataJson);
                var root = doc.RootElement;

                string pluginId = string.Empty;
                if (root.TryGetProperty("pluginId", out var pIdProp) || root.TryGetProperty("plugin_id", out pIdProp))
                {
                    pluginId = pIdProp.GetString() ?? string.Empty;
                }

                long revision = -1;
                if (root.TryGetProperty("revision", out var revProp))
                {
                    revision = revProp.GetInt64();
                }

                JsonElement stateElement;
                if (root.TryGetProperty("state", out var stateProp) &&
                    stateProp.ValueKind != JsonValueKind.Null &&
                    stateProp.ValueKind != JsonValueKind.Undefined)
                {
                    stateElement = stateProp.Clone();
                }
                else
                {
                    stateElement = JsonDocument.Parse("{}").RootElement;
                }

                await Dashboard.HandleStateChangedEventAsync(pluginId, revision, stateElement);
            }
            catch (JsonException)
            {
                // Ignore malformed JSON event payload
            }
        }
        else if (string.Equals(eventType, "catalog.changed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "catalog_changed", StringComparison.OrdinalIgnoreCase))
        {
            await Dashboard.InitializeAsync();
            if (CurrentPage == DesktopNavigationPage.Plugins || Plugins.Plugins.Count > 0)
            {
                await Plugins.InitializeAsync();
            }
        }
        else if (eventType.StartsWith("pairing.", StringComparison.OrdinalIgnoreCase) ||
                 eventType.StartsWith("pairing_", StringComparison.OrdinalIgnoreCase) ||
                 eventType.StartsWith("device.", StringComparison.OrdinalIgnoreCase) ||
                 eventType.StartsWith("device_", StringComparison.OrdinalIgnoreCase))
        {
            await Pairing.HandleEventAsync(eventType, dataJson);
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopSseStream();
            Pairing.Dispose();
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
