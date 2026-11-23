using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EzWin.Desktop.Hosting;
using EzWin.PluginAbstractions;
using EzWin.Protocol;

namespace EzWin.Desktop.Clients;

public interface IEzWinHostClient
{
    string BaseAddress { get; }
    void UpdateBaseAddress(string newBaseAddress);
    Task<ServerIdentityResponse> GetIdentityAsync(CancellationToken ct = default);
    Task<CatalogResponse> GetCatalogAsync(CancellationToken ct = default);
    Task<StateSnapshotResponse> GetStateAsync(CancellationToken ct = default);
    Task<CommandResult> ExecuteCommandAsync(string pluginId, string commandId, object? args = null, CancellationToken ct = default);

    Task<AdminPluginListResponse> GetAdminPluginsAsync(CancellationToken ct = default);
    Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId, CancellationToken ct = default);
    Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId, CancellationToken ct = default);
    Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId, CancellationToken ct = default);
    Task<string> GetPluginConfigJsonAsync(string pluginId, CancellationToken ct = default);
    Task<bool> UpdatePluginConfigAsync(string pluginId, string configJson, CancellationToken ct = default);
    Task<PluginImportResponse> ImportPluginAsync(Stream packageStream, string fileName = "plugin.ezplugin", CancellationToken ct = default);

    Task<AdminPairingListResponse> GetPairingRequestsAsync(CancellationToken ct = default);
    Task<bool> CancelPairingRequestAsync(string pairingId, CancellationToken ct = default);
    Task<DeviceListResponse> GetDevicesAsync(CancellationToken ct = default);
    Task<DeviceDto> UpdateDeviceNameAsync(string deviceId, string deviceName, CancellationToken ct = default);
    Task<bool> RevokeDeviceAsync(string deviceId, CancellationToken ct = default);

    Task<StartupStatusDto> GetStartupStatusAsync(CancellationToken ct = default);
    Task<StartupStatusDto> SetStartupStatusAsync(bool enabled, CancellationToken ct = default);
    Task<FirewallStatusDto> GetFirewallStatusAsync(int? port = null, CancellationToken ct = default);
    Task<FirewallConfigureResponse> ConfigureFirewallAsync(FirewallConfigureRequest request, CancellationToken ct = default);
    Task<HostRestartResponse> RestartHostAsync(string? reason = null, CancellationToken ct = default);
    Task<HostRestartStatusResponse> GetRestartStatusAsync(CancellationToken ct = default);
    Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default);
    Task<UpdateSystemSettingsResponse> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default);
    Task<SystemLogsResponse> GetSystemLogsAsync(int lines = 200, CancellationToken ct = default);
    Task<PingResponse> PingAsync(CancellationToken ct = default);

    Task StartEventStreamAsync(Func<string, string, Task> onEventReceived, CancellationToken ct = default);
}

public class EzWinHostClient : IEzWinHostClient, IDisposable
{
    private HttpClient _http;
    private readonly bool _ownsClient;
    private long _lastRevision = -1;

    public string BaseAddress { get; private set; }

    public EzWinHostClient(HttpClient? httpClient = null, string? baseAddress = null)
    {
        var resolved = baseAddress ?? HostEndpointResolver.ResolveBaseAddress();
        var cleanBase = (httpClient?.BaseAddress?.ToString() ?? resolved).TrimEnd('/');
        if (string.IsNullOrWhiteSpace(cleanBase))
        {
            cleanBase = HostEndpointResolver.DefaultBaseAddress;
        }
        BaseAddress = cleanBase;

        if (httpClient != null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { BaseAddress = new Uri(BaseAddress + "/") };
            _ownsClient = true;
        }
    }

    public void UpdateBaseAddress(string newBaseAddress)
    {
        if (string.IsNullOrWhiteSpace(newBaseAddress)) return;
        var cleanBase = newBaseAddress.TrimEnd('/');
        BaseAddress = cleanBase;
        if (_ownsClient)
        {
            try { _http.Dispose(); } catch { }
            _http = new HttpClient { BaseAddress = new Uri(BaseAddress + "/") };
        }
    }

    public async Task<ServerIdentityResponse> GetIdentityAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/identity", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ServerIdentityResponse>(cancellationToken: ct);
        return result ?? new ServerIdentityResponse();
    }

    public async Task<CatalogResponse> GetCatalogAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/catalog", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CatalogResponse>(cancellationToken: ct);
        return result ?? new CatalogResponse();
    }

    public async Task<StateSnapshotResponse> GetStateAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/state", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StateSnapshotResponse>(cancellationToken: ct);
        if (result != null)
        {
            _lastRevision = Math.Max(_lastRevision, result.Revision);
        }
        return result ?? new StateSnapshotResponse();
    }

    public async Task<CommandResult> ExecuteCommandAsync(string pluginId, string commandId, object? args = null, CancellationToken ct = default)
    {
        HttpContent content;
        if (args is string str)
        {
            content = new StringContent(str, Encoding.UTF8, "application/json");
        }
        else if (args != null)
        {
            content = JsonContent.Create(args);
        }
        else
        {
            content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        var response = await _http.PostAsync($"api/v3/commands/{pluginId}/{commandId}", content, ct);
        var result = await response.Content.ReadFromJsonAsync<CommandResult>(cancellationToken: ct);
        return result ?? CommandResult.Fail("UNKNOWN", "Empty response from server.");
    }

    public async Task<AdminPluginListResponse> GetAdminPluginsAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/admin/plugins", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AdminPluginListResponse>(cancellationToken: ct);
        return result ?? new AdminPluginListResponse();
    }

    public async Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/v3/admin/plugins/{pluginId}/enable", null, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PluginLifecycleResponse>(cancellationToken: ct);
        return result ?? new PluginLifecycleResponse { PluginId = pluginId };
    }

    public async Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/v3/admin/plugins/{pluginId}/disable", null, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PluginLifecycleResponse>(cancellationToken: ct);
        return result ?? new PluginLifecycleResponse { PluginId = pluginId };
    }

    public async Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/v3/admin/plugins/{pluginId}/uninstall", null, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PluginUninstallResponse>(cancellationToken: ct);
        return result ?? new PluginUninstallResponse { PluginId = pluginId };
    }

    public async Task<string> GetPluginConfigJsonAsync(string pluginId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/v3/admin/plugins/{pluginId}/config", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<bool> UpdatePluginConfigAsync(string pluginId, string configJson, CancellationToken ct = default)
    {
        var content = new StringContent(configJson, Encoding.UTF8, "application/json");
        var response = await _http.PutAsync($"api/v3/admin/plugins/{pluginId}/config", content, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<PluginImportResponse> ImportPluginAsync(Stream packageStream, string fileName = "plugin.ezplugin", CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        var streamContent = new StreamContent(packageStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(streamContent, "file", fileName);

        var response = await _http.PostAsync("api/v3/admin/plugins/import", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PluginImportResponse>(cancellationToken: ct);
        return result ?? new PluginImportResponse();
    }

    public async Task<AdminPairingListResponse> GetPairingRequestsAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/admin/pairing/requests", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AdminPairingListResponse>(cancellationToken: ct);
        return result ?? new AdminPairingListResponse();
    }

    public async Task<bool> CancelPairingRequestAsync(string pairingId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/v3/admin/pairing/requests/{pairingId}/cancel", null, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<DeviceListResponse> GetDevicesAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/devices", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<DeviceListResponse>(cancellationToken: ct);
        return result ?? new DeviceListResponse();
    }

    public async Task<DeviceDto> UpdateDeviceNameAsync(string deviceId, string deviceName, CancellationToken ct = default)
    {
        var content = JsonContent.Create(new UpdateDeviceRequest { DeviceName = deviceName });
        var response = await _http.PutAsync($"api/v3/devices/{deviceId}", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<DeviceDto>(cancellationToken: ct);
        return result ?? new DeviceDto { DeviceId = deviceId, DeviceName = deviceName };
    }

    public async Task<bool> RevokeDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/v3/devices/{deviceId}", ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<StartupStatusDto> GetStartupStatusAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/admin/system/startup", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StartupStatusDto>(cancellationToken: ct);
        return result ?? new StartupStatusDto();
    }

    public async Task<StartupStatusDto> SetStartupStatusAsync(bool enabled, CancellationToken ct = default)
    {
        var content = JsonContent.Create(new StartupUpdateRequest { Enabled = enabled });
        var response = await _http.PostAsync("api/v3/admin/system/startup", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StartupStatusDto>(cancellationToken: ct);
        return result ?? new StartupStatusDto { IsEnabled = enabled };
    }

    public async Task<FirewallStatusDto> GetFirewallStatusAsync(int? port = null, CancellationToken ct = default)
    {
        var url = port.HasValue ? $"api/v3/admin/system/firewall?port={port.Value}" : "api/v3/admin/system/firewall";
        var response = await _http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<FirewallStatusDto>(cancellationToken: ct);
        return result ?? new FirewallStatusDto();
    }

    public async Task<FirewallConfigureResponse> ConfigureFirewallAsync(FirewallConfigureRequest request, CancellationToken ct = default)
    {
        var content = JsonContent.Create(request);
        var response = await _http.PostAsync("api/v3/admin/system/firewall", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<FirewallConfigureResponse>(cancellationToken: ct);
        return result ?? new FirewallConfigureResponse();
    }

    public async Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("/api/system/settings", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SystemSettingsDto>(cancellationToken: ct);
        return result ?? new SystemSettingsDto();
    }

    public async Task<UpdateSystemSettingsResponse> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default)
    {
        var content = JsonContent.Create(request);
        var response = await _http.PutAsync("api/system/settings", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<UpdateSystemSettingsResponse>(cancellationToken: ct);
        return result ?? new UpdateSystemSettingsResponse();
    }

    public async Task<SystemLogsResponse> GetSystemLogsAsync(int lines = 200, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/system/logs?lines={lines}", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SystemLogsResponse>(cancellationToken: ct);
        return result ?? new SystemLogsResponse();
    }

    public async Task<PingResponse> PingAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("ping", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PingResponse>(cancellationToken: ct);
        return result ?? new PingResponse { Status = "ok" };
    }

    public async Task<HostRestartResponse> RestartHostAsync(string? reason = null, CancellationToken ct = default)
    {
        var content = JsonContent.Create(new HostRestartRequest { Reason = reason });
        var response = await _http.PostAsync("api/v3/admin/system/restart", content, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<HostRestartResponse>(cancellationToken: ct);
        return result ?? new HostRestartResponse { Scheduled = true, Reason = reason ?? string.Empty };
    }

    public async Task<HostRestartStatusResponse> GetRestartStatusAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/v3/admin/system/restart", ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<HostRestartStatusResponse>(cancellationToken: ct);
        return result ?? new HostRestartStatusResponse();
    }

    public async Task StartEventStreamAsync(Func<string, string, Task> onEventReceived, CancellationToken ct = default)
    {
        var url = _lastRevision >= 0 ? $"api/v3/events?since={_lastRevision}" : "api/v3/events";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        string? currentEventId = null;
        string? currentEventType = null;
        var dataBuffer = new StringBuilder();

        while (!reader.EndOfStream && !ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;

            if (line.StartsWith("id: "))
            {
                currentEventId = line["id: ".Length..].Trim();
            }
            else if (line.StartsWith("event: "))
            {
                currentEventType = line["event: ".Length..].Trim();
            }
            else if (line.StartsWith("data: "))
            {
                dataBuffer.AppendLine(line["data: ".Length..]);
            }
            else if (string.IsNullOrWhiteSpace(line))
            {
                if (dataBuffer.Length > 0)
                {
                    var dataStr = dataBuffer.ToString().Trim();
                    dataBuffer.Clear();

                    if (long.TryParse(currentEventId, out var rev))
                    {
                        if (rev <= _lastRevision)
                        {
                            continue; // Monotonic revision enforcement
                        }
                        _lastRevision = rev;
                    }

                    await onEventReceived(currentEventType ?? "message", dataStr);
                }
                currentEventType = null;
                currentEventId = null;
            }
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
