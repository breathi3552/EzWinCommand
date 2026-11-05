using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using EzWin.Desktop.Clients;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class DevicePairingViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private bool _isLoading;
    private string? _currentPairingId;
    private string? _currentPairingCode;
    private string? _currentPairingDeviceName;
    private DateTimeOffset? _pairingExpiresAt;
    private string? _statusMessage;

    public ObservableCollection<DeviceDto> PairedDevices { get; } = new();

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public string? CurrentPairingId
    {
        get => _currentPairingId;
        set { _currentPairingId = value; OnPropertyChanged(); }
    }

    public string? CurrentPairingCode
    {
        get => _currentPairingCode;
        set { _currentPairingCode = value; OnPropertyChanged(); }
    }

    public string? CurrentPairingDeviceName
    {
        get => _currentPairingDeviceName;
        set { _currentPairingDeviceName = value; OnPropertyChanged(); }
    }

    public DateTimeOffset? PairingExpiresAt
    {
        get => _pairingExpiresAt;
        set { _pairingExpiresAt = value; OnPropertyChanged(); }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public DevicePairingViewModel(IEzWinHostClient client)
    {
        _client = client;
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var pairingTask = _client.GetPairingRequestsAsync();
            var devicesTask = _client.GetDevicesAsync();

            await Task.WhenAll(pairingTask, devicesTask);

            var pairing = pairingTask.Result;
            var active = pairing.Requests.FirstOrDefault(r => r.Status == "Pending" && r.ExpiresAt > DateTimeOffset.UtcNow);

            if (active != null)
            {
                CurrentPairingId = active.PairingId;
                CurrentPairingCode = active.Code;
                CurrentPairingDeviceName = active.DeviceName;
                PairingExpiresAt = active.ExpiresAt;
            }
            else
            {
                CurrentPairingId = null;
                CurrentPairingCode = null;
                CurrentPairingDeviceName = null;
                PairingExpiresAt = null;
            }

            var devices = devicesTask.Result;
            PairedDevices.Clear();
            foreach (var d in devices.Devices)
            {
                PairedDevices.Add(d);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public virtual Task HandleEventAsync(string eventType, string dataJson)
    {
        return Task.CompletedTask;
    }

    public async Task CancelActivePairingAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPairingId)) return;

        IsLoading = true;
        try
        {
            await _client.CancelPairingRequestAsync(CurrentPairingId);
            StatusMessage = "Pairing request cancelled.";
            await InitializeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RenameDeviceAsync(string deviceId, string newName)
    {
        IsLoading = true;
        try
        {
            await _client.UpdateDeviceNameAsync(deviceId, newName);
            StatusMessage = $"Device renamed to '{newName}'.";
            await InitializeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RevokeDeviceAsync(string deviceId)
    {
        IsLoading = true;
        try
        {
            await _client.RevokeDeviceAsync(deviceId);
            StatusMessage = $"Device '{deviceId}' revoked. Active session terminated immediately.";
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
