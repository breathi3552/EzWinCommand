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
    Task<bool> CancelPairingRequestAsync(string pairingRequestId, CancellationToken ct = default);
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

    Task StartEventStreamAsync(Func<string, string, Task> onEventReceived, CancellationToken ct = default,
        long? since = null, Func<Task>? onConnected = null);
}

public class EzWinHostClient : IEzWinHostClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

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
        if (BaseAddress == cleanBase) return;
        BaseAddress = cleanBase;
    }

    private Uri Endpoint(string route) => new($"{BaseAddress}/{route}");

    public async Task<ServerIdentityResponse> GetIdentityAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/identity"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ServerIdentityResponse>(cancellationToken: ct);
        return result ?? new ServerIdentityResponse();
    }

    public async Task<CatalogResponse> GetCatalogAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/catalog"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CatalogResponse>(cancellationToken: ct);
        return result ?? new CatalogResponse();
    }

    public async Task<StateSnapshotResponse> GetStateAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/state"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StateSnapshotResponse>(cancellationToken: ct);
        return result ?? new StateSnapshotResponse();
    }

    public async Task<CommandResult> ExecuteCommandAsync(string pluginId, string commandId, object? args = null, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(args ?? new { });
        using var response = await _http.PostAsync(Endpoint($"api/v3/commands/{Uri.EscapeDataString(pluginId)}/{Uri.EscapeDataString(commandId)}"), content, ct);
        var result = await response.Content.ReadFromJsonAsync<CommandResult>(cancellationToken: ct);
        return result ?? CommandResult.Fail("Empty response from server.", "EMPTY_RESPONSE");
    }

    public async Task<AdminPluginListResponse> GetAdminPluginsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/admin/plugins"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AdminPluginListResponse>(cancellationToken: ct);
        return result ?? new AdminPluginListResponse();
    }

    public async Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(Endpoint($"api/v3/admin/plugins/{pluginId}/enable"), null, ct);
        var result = await response.Content.ReadFromJsonAsync<PluginLifecycleResponse>(cancellationToken: ct);
        return result ?? new PluginLifecycleResponse { PluginId = pluginId };
    }

    public async Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(Endpoint($"api/v3/admin/plugins/{pluginId}/disable"), null, ct);
        var result = await response.Content.ReadFromJsonAsync<PluginLifecycleResponse>(cancellationToken: ct);
        return result ?? new PluginLifecycleResponse { PluginId = pluginId };
    }

    public async Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(Endpoint($"api/v3/admin/plugins/{pluginId}/uninstall"), null, ct);
        var result = await response.Content.ReadFromJsonAsync<PluginUninstallResponse>(cancellationToken: ct);
        return result ?? new PluginUninstallResponse { PluginId = pluginId };
    }

    public async Task<string> GetPluginConfigJsonAsync(string pluginId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint($"api/v3/admin/plugins/{pluginId}/config"), ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<bool> UpdatePluginConfigAsync(string pluginId, string configJson, CancellationToken ct = default)
    {
        using var content = new StringContent(configJson, Encoding.UTF8, "application/json");
        using var response = await _http.PutAsync(Endpoint($"api/v3/admin/plugins/{pluginId}/config"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        return true;
    }

    public async Task<PluginImportResponse> ImportPluginAsync(Stream packageStream, string fileName = "plugin.ezplugin", CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        var streamContent = new StreamContent(packageStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(streamContent, "file", fileName);

        using var response = await _http.PostAsync(Endpoint("api/v3/admin/plugins/import"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<PluginImportResponse>(cancellationToken: ct);
        return result ?? new PluginImportResponse();
    }

    public async Task<AdminPairingListResponse> GetPairingRequestsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/admin/pairing/requests"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AdminPairingListResponse>(cancellationToken: ct);
        return result ?? new AdminPairingListResponse();
    }

    public async Task<bool> CancelPairingRequestAsync(string pairingRequestId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync(Endpoint($"api/v3/admin/pairing/requests/{Uri.EscapeDataString(pairingRequestId)}/cancel"), null, ct);
        await EnsureAdminSuccessAsync(response, ct);
        return true;
    }

    public async Task<DeviceListResponse> GetDevicesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/devices"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<DeviceListResponse>(cancellationToken: ct);
        return result ?? new DeviceListResponse();
    }

    public async Task<DeviceDto> UpdateDeviceNameAsync(string deviceId, string deviceName, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(new UpdateDeviceRequest { DeviceName = deviceName });
        using var response = await _http.PutAsync(Endpoint($"api/v3/devices/{deviceId}"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<DeviceDto>(cancellationToken: ct);
        return result ?? new DeviceDto { DeviceId = deviceId, DeviceName = deviceName };
    }

    public async Task<bool> RevokeDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync(Endpoint($"api/v3/devices/{deviceId}"), ct);
        await EnsureAdminSuccessAsync(response, ct);
        return true;
    }

    public async Task<StartupStatusDto> GetStartupStatusAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/admin/system/startup"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StartupStatusDto>(cancellationToken: ct);
        return result ?? new StartupStatusDto();
    }

    public async Task<StartupStatusDto> SetStartupStatusAsync(bool enabled, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(new StartupUpdateRequest { Enabled = enabled });
        using var response = await _http.PostAsync(Endpoint("api/v3/admin/system/startup"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<StartupStatusDto>(cancellationToken: ct);
        return result ?? throw new InvalidDataException("后台服务未返回开机自启状态。");
    }

    public async Task<FirewallStatusDto> GetFirewallStatusAsync(int? port = null, CancellationToken ct = default)
    {
        var url = port.HasValue ? $"api/v3/admin/system/firewall?port={port.Value}" : "api/v3/admin/system/firewall";
        using var response = await _http.GetAsync(Endpoint(url), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<FirewallStatusDto>(cancellationToken: ct);
        return result ?? new FirewallStatusDto();
    }

    public async Task<FirewallConfigureResponse> ConfigureFirewallAsync(FirewallConfigureRequest request, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(request);
        using var response = await _http.PostAsync(Endpoint("api/v3/admin/system/firewall"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<FirewallConfigureResponse>(cancellationToken: ct);
        return result ?? new FirewallConfigureResponse();
    }

    public async Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/admin/system/settings"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SystemSettingsDto>(cancellationToken: ct);
        return result ?? new SystemSettingsDto();
    }

    public async Task<UpdateSystemSettingsResponse> UpdateSystemSettingsAsync(UpdateSystemSettingsRequest request, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(request);
        using var response = await _http.PutAsync(Endpoint("api/v3/admin/system/settings"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<UpdateSystemSettingsResponse>(cancellationToken: ct);
        return result ?? new UpdateSystemSettingsResponse();
    }

    public async Task<SystemLogsResponse> GetSystemLogsAsync(int lines = 200, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint($"api/v3/admin/system/logs?lines={lines}"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SystemLogsResponse>(cancellationToken: ct);
        return result ?? new SystemLogsResponse();
    }

    public async Task<PingResponse> PingAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("ping"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PingResponse>(cancellationToken: ct);
        return result ?? throw new InvalidDataException("后台服务未返回健康检查状态。");
    }

    public async Task<HostRestartResponse> RestartHostAsync(string? reason = null, CancellationToken ct = default)
    {
        using var content = JsonContent.Create(new HostRestartRequest { Reason = reason });
        using var response = await _http.PostAsync(Endpoint("api/v3/admin/system/restart"), content, ct);
        await EnsureAdminSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<HostRestartResponse>(cancellationToken: ct);
        return result ?? throw new InvalidDataException("后台服务未返回重启结果。");
    }

    public async Task<HostRestartStatusResponse> GetRestartStatusAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(Endpoint("api/v3/admin/system/restart"), ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<HostRestartStatusResponse>(cancellationToken: ct);
        return result ?? new HostRestartStatusResponse();
    }

    public async Task StartEventStreamAsync(Func<string, string, Task> onEventReceived, CancellationToken ct = default,
        long? since = null, Func<Task>? onConnected = null)
    {
        var route = since is >= 0 ? $"api/v3/events?since={since}" : "api/v3/events";
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(route));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (onConnected != null)
            await onConnected();

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        string? currentEventType = null;
        var dataBuffer = new StringBuilder();

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (line.Length == 0)
            {
                if (dataBuffer.Length > 0)
                {
                    var data = dataBuffer.ToString(0, dataBuffer.Length - 1);
                    dataBuffer.Clear();
                    ct.ThrowIfCancellationRequested();
                    await onEventReceived(currentEventType ?? "message", data);
                }
                currentEventType = null;
                continue;
            }

            if (line[0] == ':') continue;
            var separator = line.IndexOf(':');
            var field = separator < 0 ? line : line[..separator];
            ReadOnlyMemory<char> value = separator < 0 ? default : line.AsMemory(separator + 1);
            if (!value.IsEmpty && value.Span[0] == ' ') value = value[1..];
            if (field == "event")
                currentEventType = value.ToString();
            else if (field == "data")
                dataBuffer.Append(value.Span).Append('\n');
        }
    }

    private static async Task EnsureAdminSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            var error = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            if (error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                throw new HttpRequestException(message.GetString(), null, response.StatusCode);
        }
        response.EnsureSuccessStatusCode();
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
