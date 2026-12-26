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
    private CancellationTokenSource? _countdownCts;
    private bool _disposed;
    private int _pairingVersion;
    private int _deviceVersion;
    private DateTimeOffset? _lockedUntil;
    private string? _lockedCode;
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
    public ObservableCollection<AdminPairingRequestDto> PairingRequests { get; } = new();

    public int LockedSeconds => _lockedUntil is { } until
        ? Math.Max(0, (int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalSeconds))
        : 0;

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

    public Task InitializeAsync() => InitializeWithCancellationAsync(default);

    internal async Task InitializeWithCancellationAsync(CancellationToken ct)
    {
        if (_disposed || IsLoading) return;
        IsLoading = true;
        try
        {
            var identityTask = _client.GetIdentityAsync(ct);
            await Task.WhenAll(identityTask, RefreshPairingRequestsAsync(ct), RefreshDevicesAsync(ct));
            if (_disposed || ct.IsCancellationRequested) return;

            var identity = await identityTask;
            ServerDisplayName = identity.DisplayName;
            ServerPort = identity.Port ?? 8080;
            LanConnectionUrls.Clear();
            foreach (var address in identity.Addresses)
                LanConnectionUrls.Add($"http://{address}:{ServerPort}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_disposed) StatusMessage = $"加载设备配对页面失败：{ex.Message}";
        }
        finally
        {
            if (!_disposed) IsLoading = false;
        }
    }

    internal async Task HandleEventAsync(string eventType, string dataJson, CancellationToken ct)
    {
        if (_disposed || ct.IsCancellationRequested) return;
        JsonElement data;
        try { data = JsonSerializer.Deserialize<JsonElement>(dataJson); }
        catch (JsonException) { return; }
        if (data.ValueKind != JsonValueKind.Object) return;

        string? ReadString(string key) =>
            data.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() : null;
        DateTimeOffset? ReadTime(string key) =>
            data.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String &&
            property.TryGetDateTimeOffset(out var timestamp) ? timestamp : null;

        var id = ReadString("pairingId") ?? ReadString("requestId") ?? ReadString("pairing_id");
        switch (eventType.ToLowerInvariant())
        {
            case "pairing.code_generated":
            case "pairing_code_generated":
                await RefreshPairingRequestsAsync(ct, id);
                if (!_disposed && !ct.IsCancellationRequested && CurrentPairingId == id && HasActivePairing)
                    StatusMessage = $"收到设备【{CurrentPairingDeviceName}】的配对请求，请在手机端输入配对码。";
                break;
            case "pairing.locked":
            case "pairing_locked":
                _pairingVersion++;
                var locked = PairingRequests.FirstOrDefault(request => request.PairingId == (id ?? CurrentPairingId));
                var until = ReadTime("lockedUntil");
                if (locked != null)
                {
                    locked.Status = "Locked";
                    locked.LockedUntil = until;
                    UpdateRequest(locked);
                }
                if (id == null || id == CurrentPairingId)
                {
                    _lockedCode = CurrentPairingCode;
                    _lockedUntil = until;
                    CurrentPairingCode = null;
                    OnPropertyChanged(nameof(LockedSeconds));
                }
                StatusMessage = ReadString("message") ?? "验证码连续错误过多，配对请求已锁定。";
                break;
            case "pairing.failed":
            case "pairing_failed":
                StatusMessage = data.TryGetProperty("remainingAttempts", out var attempts) && attempts.TryGetInt32(out var count)
                    ? $"配对码校验失败，剩余尝试次数：{count}"
                    : ReadString("message") ?? "配对码校验失败，请核对后重试。";
                break;
            case "pairing.expired":
            case "pairing_expired":
                CompleteRequest(id, "配对请求已超时过期。");
                break;
            case "pairing.cancelled":
            case "pairing_cancelled":
                CompleteRequest(id, "配对请求已取消。");
                break;
            case "pairing.succeeded":
            case "pairing_succeeded":
                CompleteRequest(id, "设备配对成功！");
                await RefreshDevicesAsync(ct);
                break;
            case "device.paired":
            case "device_paired":
                StatusMessage = "设备配对成功！";
                await RefreshDevicesAsync(ct);
                break;
            case "device.updated":
            case "device_updated":
                StatusMessage = "设备名称已更新。";
                await RefreshDevicesAsync(ct);
                break;
            case "device.revoked":
            case "device_revoked":
                StatusMessage = "设备访问权限已成功撤销。";
                await RefreshDevicesAsync(ct);
                break;
        }
    }

    private void UpdateRequest(AdminPairingRequestDto request)
    {
        var existing = PairingRequests.FirstOrDefault(r => r.PairingId == request.PairingId);
        if (existing != null)
            PairingRequests[PairingRequests.IndexOf(existing)] = request;
        else
            PairingRequests.Insert(0, request);
    }

    private async Task RefreshPairingRequestsAsync(CancellationToken ct, string? preferredId = null)
    {
        var version = ++_pairingVersion;
        var response = await _client.GetPairingRequestsAsync(ct);
        if (_disposed || ct.IsCancellationRequested || version != _pairingVersion) return;
        var selected = preferredId ?? CurrentPairingId;
        PairingRequests.Clear();
        foreach (var request in response.Requests.Where(r => (r.Status is "Pending" or "Locked") && r.ExpiresAt > DateTimeOffset.UtcNow))
            PairingRequests.Add(request);
        SelectRequest(PairingRequests.FirstOrDefault(r => r.PairingId == selected) ?? PairingRequests.FirstOrDefault());
    }

    public Task RefreshDevicesAsync() => RefreshDevicesAsync(default);

    private async Task RefreshDevicesAsync(CancellationToken ct)
    {
        var version = ++_deviceVersion;
        try
        {
            var devices = await _client.GetDevicesAsync(ct);
            if (_disposed || ct.IsCancellationRequested || version != _deviceVersion) return;
            PairedDevices.Clear();
            foreach (var device in devices.Devices)
                PairedDevices.Add(device);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_disposed) StatusMessage = $"刷新设备列表失败：{ex.Message}";
        }
    }

    internal void SelectRequest(AdminPairingRequestDto? request)
    {
        StopCountdown();
        _lockedUntil = request?.LockedUntil;
        _lockedCode = request?.Code;
        CurrentPairingId = request?.PairingId;
        CurrentPairingDeviceName = request?.DeviceName;
        PairingExpiresAt = request?.ExpiresAt;
        CurrentPairingCode = LockedSeconds == 0 && IsPairingCode(request?.Code) ? request!.Code : null;
        OnPropertyChanged(nameof(LockedSeconds));
        RemainingSeconds = request == null ? 0 : SecondsUntil(request.ExpiresAt);
        if (request != null)
        {
            _countdownCts = new CancellationTokenSource();
            _ = RunCountdownAsync(request, _countdownCts.Token);
        }
    }

    private async Task RunCountdownAsync(AdminPairingRequestDto request, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct) && !ct.IsCancellationRequested)
            {
                RemainingSeconds = SecondsUntil(request.ExpiresAt);
                if (RemainingSeconds == 0)
                {
                    CompleteRequest(request.PairingId, "配对请求已超时过期。");
                    return;
                }
                OnPropertyChanged(nameof(LockedSeconds));
                if (_lockedUntil.HasValue && LockedSeconds == 0)
                {
                    _lockedUntil = null;
                    if (IsPairingCode(_lockedCode)) CurrentPairingCode = _lockedCode;
                    StatusMessage = "锁定结束，可以在手机端继续输入配对码。";
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private static int SecondsUntil(DateTimeOffset time) =>
        Math.Max(0, (int)Math.Ceiling((time - DateTimeOffset.UtcNow).TotalSeconds));

    private static bool IsPairingCode(string? code) =>
        code is { Length: 4 } && code.All(c => c is >= '0' and <= '9');

    private void CompleteRequest(string? id, string message)
    {
        _pairingVersion++;
        id ??= CurrentPairingId;
        var request = PairingRequests.FirstOrDefault(r => r.PairingId == id);
        if (request != null) PairingRequests.Remove(request);
        if (CurrentPairingId == id)
        {
            SelectRequest(PairingRequests.FirstOrDefault());
        }
        StatusMessage = message;
    }

    private void StopCountdown()
    {
        var source = _countdownCts;
        _countdownCts = null;
        source?.Cancel();
        source?.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        StopCountdown();
    }

    public Task CancelActivePairingAsync()
    {
        if (CurrentPairingId is not { } id) return Task.CompletedTask;
        return RunManagementActionAsync(async () =>
        {
            if (!await _client.CancelPairingRequestAsync(id))
                throw new InvalidOperationException("请求已失效或无法取消。");
            CompleteRequest(id, "配对请求已取消。");
        }, "取消配对请求失败");
    }

    public Task RenameDeviceAsync(string deviceId, string newName) => RunManagementActionAsync(async () =>
    {
        await _client.UpdateDeviceNameAsync(deviceId, newName);
        StatusMessage = $"设备已重命名为【{newName}】。";
        await RefreshDevicesAsync();
    }, "重命名设备失败");

    public Task RevokeDeviceAsync(string deviceId) => RunManagementActionAsync(async () =>
    {
        if (!await _client.RevokeDeviceAsync(deviceId))
            throw new InvalidOperationException("设备已不存在或无法撤销。");
        StatusMessage = $"已撤销设备【{deviceId}】的访问凭证，活动连接已立即终止。";
        await RefreshDevicesAsync();
    }, "撤销设备授权失败");

    private async Task RunManagementActionAsync(Func<Task> action, string error)
    {
        if (_disposed || IsLoading) return;
        IsLoading = true;
        try { await action(); }
        catch (Exception ex)
        {
            if (!_disposed) StatusMessage = $"{error}：{ex.Message}";
        }
        finally
        {
            if (!_disposed) IsLoading = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
