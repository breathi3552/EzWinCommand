using System.Text.Json.Serialization;

namespace EzWin.Protocol;

public class AdminPluginItemDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Ready";

    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; } = true;

    [JsonPropertyName("isBundled")]
    public bool IsBundled { get; set; }

    [JsonPropertyName("hasStagingUpdate")]
    public bool HasStagingUpdate { get; set; }

    [JsonPropertyName("isPendingDelete")]
    public bool IsPendingDelete { get; set; }

    [JsonPropertyName("faultReason")]
    public string? FaultReason { get; set; }

    [JsonPropertyName("configSchema")]
    public string? ConfigSchema { get; set; }
}

public class PluginSummaryDto : AdminPluginItemDto
{
}

public class PluginDetailDto : AdminPluginItemDto
{
    [JsonPropertyName("pluginDir")]
    public string? PluginDir { get; set; }

    [JsonPropertyName("configJson")]
    public string? ConfigJson { get; set; }
}

public class AdminPluginListResponse
{
    [JsonPropertyName("plugins")]
    public List<AdminPluginItemDto> Plugins { get; set; } = new();
}

public class PluginLifecycleResponse
{
    [JsonPropertyName("pluginId")]
    public string PluginId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public class PluginImportResponse
{
    [JsonPropertyName("pluginId")]
    public string PluginId { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("restartRequired")]
    public bool RestartRequired { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public class PluginUninstallResponse
{
    [JsonPropertyName("pluginId")]
    public string PluginId { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("restartRequired")]
    public bool RestartRequired { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public class HostConfigDto
{
    [JsonPropertyName("host")]
    public string Host { get; set; } = "0.0.0.0";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 8080;

    [JsonPropertyName("disabledPlugins")]
    public List<string> DisabledPlugins { get; set; } = new();
}
