using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class DevicePairingViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IEzWinHostClient _client;
    private readonly object _timerLock = new();
    private CancellationTokenSource? _countdownCts;
    private bool _isLoading;
    private string _serverDisplayName = string.Empty;
    private int _serverPort = 8080;
    private int _remainingSeconds;
    private string? _currentPairingId;
    private string? _currentPairingCode;
    private string? _currentPairingDeviceName;
    private DateTimeOffset? _pairingExpiresAt;
    private string? _statusMessage;

    public string ServerDisplayName
    {
        get => _serverDisplayName;
        private set { _serverDisplayName = value; OnPropertyChanged(); }
    }

    public int ServerPort
    {
        get => _serverPort;
        private set { _serverPort = value; OnPropertyChanged(); }
    }

    public ObservableCollection<string> LanConnectionUrls { get; } = new();

    public int RemainingSeconds
    {
        get => _remainingSeconds;
        private set
        {
            _remainingSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActivePairing));
        }
    }

    public bool HasActivePairing => !string.IsNullOrWhiteSpace(CurrentPairingCode) && RemainingSeconds > 0;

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

    public string? ActivePairingId
    {
        get => CurrentPairingId;
        set => CurrentPairingId = value;
    }

    public string? CurrentPairingCode
    {
        get => _currentPairingCode;
        set
        {
            _currentPairingCode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActivePairing));
        }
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
            var identityTask = _client.GetIdentityAsync();
            var pairingTask = _client.GetPairingRequestsAsync();
            var devicesTask = _client.GetDevicesAsync();

            await Task.WhenAll(identityTask, pairingTask, devicesTask);

            var identity = identityTask.Result;
            if (identity != null)
            {
                ServerDisplayName = identity.DisplayName ?? string.Empty;
                ServerPort = identity.Port ?? 8080;
            }

            LanConnectionUrls.Clear();
            if (identity?.Addresses != null && identity.Addresses.Count > 0)
            {
                foreach (var addr in identity.Addresses)
                {
                    LanConnectionUrls.Add($"http://{addr}:{ServerPort}");
                }
            }
            if (LanConnectionUrls.Count == 0)
            {
                LanConnectionUrls.Add($"http://127.0.0.1:{ServerPort}");
            }

            var pairing = pairingTask.Result;
            var active = pairing?.Requests?.FirstOrDefault(r => r.Status == "Pending" && r.ExpiresAt > DateTimeOffset.UtcNow);

            if (active != null)
            {
                CurrentPairingId = active.PairingId;
                CurrentPairingCode = active.Code;
                CurrentPairingDeviceName = active.DeviceName;
                PairingExpiresAt = active.ExpiresAt;
                StartCountdown(active.ExpiresAt);
            }
            else
            {
                ClearActivePairing();
            }

            var devices = devicesTask.Result;
            PairedDevices.Clear();
            if (devices?.Devices != null)
            {
                foreach (var d in devices.Devices)
                {
                    PairedDevices.Add(d);
                }
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public virtual async Task HandleEventAsync(string eventType, string dataJson)
    {
        if (string.Equals(eventType, "pairing.code_generated", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(eventType, "pairing_code_generated", StringComparison.OrdinalIgnoreCase))
        {
            await HandleCodeGeneratedEventAsync(dataJson);
        }
        else if (string.Equals(eventType, "pairing.succeeded", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "pairing_succeeded", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "device.paired", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "device_paired", StringComparison.OrdinalIgnoreCase))
        {
            ClearActivePairing();
            StatusMessage = "设备配对成功！";
            await RefreshDevicesAsync();
        }
        else if (string.Equals(eventType, "pairing.locked", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "pairing_locked", StringComparison.OrdinalIgnoreCase))
        {
            ClearActivePairing();
            StatusMessage = "验证码连续错误过多，配对请求已锁定，请稍后重新发起请求。";
        }
        else if (string.Equals(eventType, "pairing.expired", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "pairing_expired", StringComparison.OrdinalIgnoreCase))
        {
            ClearActivePairing();
            StatusMessage = "配对请求已超时过期。";
        }
        else if (string.Equals(eventType, "pairing.cancelled", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "pairing_cancelled", StringComparison.OrdinalIgnoreCase))
        {
            ClearActivePairing();
            StatusMessage = "配对请求已取消。";
        }
        else if (string.Equals(eventType, "pairing.failed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "pairing_failed", StringComparison.OrdinalIgnoreCase))
        {
            int? remainingAttempts = null;
            string? msg = null;
            if (!string.IsNullOrWhiteSpace(dataJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(dataJson);
                    if (doc.RootElement.TryGetProperty("remainingAttempts", out var raProp) && raProp.TryGetInt32(out var ra))
                    {
                        remainingAttempts = ra;
                    }
                    if (doc.RootElement.TryGetProperty("message", out var mProp))
                    {
                        msg = mProp.GetString();
                    }
                }
                catch { }
            }

            if (remainingAttempts.HasValue)
            {
                StatusMessage = $"配对码校验失败，剩余尝试次数：{remainingAttempts.Value}";
            }
            else
            {
                StatusMessage = msg ?? "配对码校验失败，请核对后重试。";
            }
        }
        else if (string.Equals(eventType, "device.updated", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "device_updated", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "设备名称已更新。";
            await RefreshDevicesAsync();
        }
        else if (string.Equals(eventType, "device.revoked", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(eventType, "device_revoked", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "设备访问权限已成功撤销。";
            await RefreshDevicesAsync();
        }
    }
    public async Task RefreshDevicesAsync()
    {
        try
        {
            var devices = await _client.GetDevicesAsync();
            PairedDevices.Clear();
            if (devices?.Devices != null)
            {
                foreach (var d in devices.Devices)
                {
                    PairedDevices.Add(d);
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"刷新设备列表失败：{ex.Message}";
        }
    }

    private async Task HandleCodeGeneratedEventAsync(string dataJson)
    {
        string? pairingId = null;
        string? code = null;
        string? deviceName = null;
        DateTimeOffset? expiresAt = null;

        if (!string.IsNullOrWhiteSpace(dataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(dataJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("requestId", out var rIdProp))
                {
                    pairingId = rIdProp.GetString();
                }
                if (string.IsNullOrWhiteSpace(pairingId) && (root.TryGetProperty("pairingId", out var pIdProp) || root.TryGetProperty("pairing_id", out pIdProp)))
                {
                    pairingId = pIdProp.GetString();
                }
                if (root.TryGetProperty("code", out var codeProp))
                {
                    code = codeProp.GetString();
                }
                if (root.TryGetProperty("deviceName", out var dnProp) || root.TryGetProperty("device_name", out dnProp))
                {
                    deviceName = dnProp.GetString();
                }
                if (root.TryGetProperty("expiresAt", out var expProp) || root.TryGetProperty("expires_at", out expProp))
                {
                    if (expProp.TryGetDateTimeOffset(out var parsedDto))
                    {
                        expiresAt = parsedDto;
                    }
                    else if (DateTimeOffset.TryParse(expProp.GetString(), out var parsedStr))
                    {
                        expiresAt = parsedStr;
                    }
                }
            }
            catch (JsonException)
            {
                // Fallback to GetPairingRequestsAsync below
            }
        }

        if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(pairingId) && expiresAt.HasValue)
        {
            CurrentPairingId = pairingId;
            CurrentPairingCode = code;
            CurrentPairingDeviceName = string.IsNullOrWhiteSpace(deviceName) ? "未知设备" : deviceName;
            PairingExpiresAt = expiresAt;
            StatusMessage = $"收到设备【{CurrentPairingDeviceName}】的配对请求，请在手机端输入上方配对码。";
            StartCountdown(expiresAt.Value);
        }
        else
        {
            try
            {
                var pairingResponse = await _client.GetPairingRequestsAsync();
                var active = pairingResponse?.Requests?.FirstOrDefault(r => r.Status == "Pending" && r.ExpiresAt > DateTimeOffset.UtcNow);
                if (active != null)
                {
                    CurrentPairingId = active.PairingId;
                    CurrentPairingCode = active.Code;
                    CurrentPairingDeviceName = active.DeviceName;
                    PairingExpiresAt = active.ExpiresAt;
                    StartCountdown(active.ExpiresAt);
                }
                else
                {
                    ClearActivePairing();
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to fetch pairing requests: {ex.Message}";
            }
        }
    }

    private void StartCountdown(DateTimeOffset expiresAt)
    {
        StopCountdown();
        UpdateRemaining(expiresAt);

        lock (_timerLock)
        {
            _countdownCts = new CancellationTokenSource();
            var token = _countdownCts.Token;

            _ = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (!await timer.WaitForNextTickAsync(token))
                            break;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (token.IsCancellationRequested)
                        break;

                    var remaining = UpdateRemaining(expiresAt);
                    if (remaining <= 0)
                    {
                        ClearActivePairing();
                        break;
                    }
                }
            }, token);
        }
    }

    private int UpdateRemaining(DateTimeOffset expiresAt)
    {
        var remaining = (int)Math.Max(0, Math.Ceiling((expiresAt - DateTimeOffset.UtcNow).TotalSeconds));
        RemainingSeconds = remaining;
        return remaining;
    }

    private void StopCountdown()
    {
        lock (_timerLock)
        {
            if (_countdownCts != null)
            {
                try
                {
                    _countdownCts.Cancel();
                    _countdownCts.Dispose();
                }
                catch { }
                _countdownCts = null;
            }
        }
    }

    private void ClearActivePairing()
    {
        StopCountdown();
        CurrentPairingId = null;
        CurrentPairingCode = null;
        CurrentPairingDeviceName = null;
        PairingExpiresAt = null;
        RemainingSeconds = 0;
    }

    public void Dispose()
    {
        StopCountdown();
    }

    public async Task CancelActivePairingAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPairingId)) return;

        IsLoading = true;
        try
        {
            await _client.CancelPairingRequestAsync(CurrentPairingId);
            StatusMessage = "配对请求已取消。";
            ClearActivePairing();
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
            StatusMessage = $"设备已重命名为【{newName}】。";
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
            StatusMessage = $"已撤销设备【{deviceId}】的访问凭证，活动连接已立即终止。";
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
