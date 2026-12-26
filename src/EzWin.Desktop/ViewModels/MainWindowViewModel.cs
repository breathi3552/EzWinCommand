using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Protocol;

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
    private string _connectionStatusText = "未连接";
    private bool _isPairingBannerVisible;
    private bool _disposed;
    private string? _dismissedPairingRequestId;

    public event Action? RequestClose;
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

    public bool IsPairingBannerVisible
    {
        get => _isPairingBannerVisible;
        private set { _isPairingBannerVisible = value; OnPropertyChanged(); }
    }

    public string PairingBannerText =>
        $"收到配对请求“{Pairing.CurrentPairingDeviceName ?? "移动设备"}”。\n" +
        $"配对请求 ID：{Pairing.CurrentPairingRequestId}\n配对码：{Pairing.CurrentPairingCode}（剩余 {Pairing.RemainingSeconds} 秒）";

    public void DismissPairingBanner()
    {
        _dismissedPairingRequestId = Pairing.CurrentPairingRequestId;
        IsPairingBannerVisible = false;
    }
    public DesktopNavigationPage CurrentPage
    {
        get => _currentPage;
        set
        {
            if (_currentPage == value) return;
            _currentPage = value;
            OnPropertyChanged();
            UpdatePairingBanner();
        }
    }

    public MainWindowViewModel(IEzWinHostClient client, HostProcessSupervisor? supervisor = null)
    {
        _client = client;
        _supervisor = supervisor;
        Dashboard = new ControlDashboardViewModel(client);
        Plugins = new PluginManagementViewModel(client, supervisor: supervisor);
        Pairing = new DevicePairingViewModel(client);
        Settings = new SystemSettingsViewModel(client);
        Pairing.PropertyChanged += OnPairingChanged;
        Settings.OnHostRestartedAsync = async () =>
        {
            await ReconnectWithUpdatedEndpointAsync();
            if (!IsConnected) throw new InvalidOperationException(ConnectionStatusText);
        };
    }

    private void OnPairingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Pairing.HasActivePairing) or nameof(Pairing.CurrentPairingDeviceName)
            or nameof(Pairing.CurrentPairingRequestId) or nameof(Pairing.RemainingSeconds))
            UpdatePairingBanner();
    }

    private void UpdatePairingBanner()
    {
        OnPropertyChanged(nameof(PairingBannerText));
        IsPairingBannerVisible = Pairing.HasActivePairing && CurrentPage != DesktopNavigationPage.Pairing &&
            Pairing.CurrentPairingRequestId != _dismissedPairingRequestId;
    }

    public async Task InitializeAsync()
    {
        if (_disposed) return;
        StopSseStream();
        _sseCts = new CancellationTokenSource();
        var token = _sseCts.Token;
        IsConnected = false;
        IsConnecting = true;
        ConnectionStatusText = "正在连接后台服务...";

        try
        {
            if (_supervisor != null)
            {
                await _supervisor.EnsureHostRunningAsync(ct: token);
                _client.UpdateBaseAddress(HostEndpointResolver.ResolveBaseAddress());
            }

            await Dashboard.InitializeAsync(token, resetRevision: true);
            token.ThrowIfCancellationRequested();
            SetConnected();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            IsConnected = false;
            IsConnecting = false;
            ConnectionStatusText = $"离线：{ex.Message}";
        }
        if (!token.IsCancellationRequested)
            _sseTask = RunSseLoopAsync(token, reconnecting: !IsConnected);
    }

    private void SetConnected()
    {
        IsConnected = true;
        IsConnecting = false;
        ConnectionStatusText = $"已连接 ({new Uri(_client.BaseAddress).Authority})";
    }

    private void StopSseStream()
    {
        var source = _sseCts;
        _sseCts = null;
        source?.Cancel();
        source?.Dispose();
    }

    private async Task RunSseLoopAsync(CancellationToken token, bool reconnecting)
    {
        var delay = ReconnectDelay;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (reconnecting)
                {
                    await Task.Delay(delay, token);
                    if (_supervisor != null)
                        _client.UpdateBaseAddress(HostEndpointResolver.ResolveBaseAddress());
                }

                var canResetFromStream = !reconnecting;
                await _client.StartEventStreamAsync(
                    (eventType, dataJson) =>
                    {
                        var canReset = canResetFromStream;
                        if (eventType is "state.changed" or "state_changed" or "state.snapshot" or "state_snapshot")
                            canResetFromStream = false;
                        return ProcessSseEventAsync(eventType, dataJson, token, canReset);
                    },
                    token, reconnecting ? null : Dashboard.LastRevision, async () =>
                    {
                        if (reconnecting)
                        {
                            await Dashboard.InitializeAsync(token, resetRevision: true);
                            if (CurrentPage == DesktopNavigationPage.Plugins || Plugins.Plugins.Count > 0)
                                await Plugins.InitializeAsync();
                        }
                        await Pairing.InitializeWithCancellationAsync(token);
                        token.ThrowIfCancellationRequested();
                        SetConnected();
                        delay = ReconnectDelay;
                    });
                token.ThrowIfCancellationRequested();
                ConnectionStatusText = "动态更新已断开，正在重连...";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                ConnectionStatusText = $"正在重连：{ex.Message}";
            }
            IsConnected = false;
            IsConnecting = false;
            if (reconnecting) delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 10000));
            reconnecting = true;
        }
    }

    private async Task ProcessSseEventAsync(string eventType, string dataJson, CancellationToken ct, bool allowRevisionReset)
    {
        if (_disposed || ct.IsCancellationRequested) return;
        if (string.Equals(eventType, "state.changed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(eventType, "state_changed", StringComparison.OrdinalIgnoreCase))
        {
            StateChangedEvent? update;
            try { update = JsonSerializer.Deserialize<StateChangedEvent>(dataJson); }
            catch (JsonException) { return; }
            if (update is { PluginId.Length: > 0, State: JsonElement state })
                await Dashboard.HandleStateChangedEventAsync(update.PluginId, update.Revision, state, ct);
        }
        else if (string.Equals(eventType, "state.snapshot", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "state_snapshot", StringComparison.OrdinalIgnoreCase))
        {
            StateSnapshotResponse? snapshot;
            try { snapshot = JsonSerializer.Deserialize<StateSnapshotResponse>(dataJson); }
            catch (JsonException) { return; }
            if (snapshot != null)
                Dashboard.ApplyStateSnapshot(snapshot, resetRevision: allowRevisionReset);
        }
        else if (string.Equals(eventType, "catalog.changed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "catalog_changed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "plugin.catalog_changed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "plugin_catalog_changed", StringComparison.OrdinalIgnoreCase))
        {
            await Dashboard.InitializeAsync(ct);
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
            await Pairing.HandleEventAsync(eventType, dataJson, ct);
        }
        else if (string.Equals(eventType, "host.shutting_down", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "host_shutting_down", StringComparison.OrdinalIgnoreCase))
        {
            StopSseStream();
            IsConnected = false;
            ConnectionStatusText = "后台服务正在退出...";
            RequestClose?.Invoke();
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || _disposed) return;
        _disposed = true;
        StopSseStream();
        Pairing.PropertyChanged -= OnPairingChanged;
        Pairing.Dispose();
        Settings.OnHostRestartedAsync = null;
    }

    public Task ReconnectAsync() => InitializeAsync();

    public Task ReconnectWithUpdatedEndpointAsync() => ReconnectWithUpdatedEndpointAsync(null);

    public async Task ReconnectWithUpdatedEndpointAsync(string? newBaseAddress)
    {
        var target = newBaseAddress ?? HostEndpointResolver.ResolveBaseAddress();
        _client.UpdateBaseAddress(target);
        await InitializeAsync();
    }

    public async Task NavigateToAsync(DesktopNavigationPage page)
    {
        CurrentPage = page;
        switch (page)
        {
            case DesktopNavigationPage.Dashboard:
                if (Dashboard.LastRevision < 0 && !IsConnecting)
                    await Dashboard.RefreshAllAsync();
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
