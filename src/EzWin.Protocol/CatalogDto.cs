using System.Text.Json.Serialization;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Protocol;

public class CatalogResponse
{
    [JsonPropertyName("plugins")]
    public List<PluginCatalogItemDto> Plugins { get; set; } = new();
}

public class PluginCatalogItemDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("isBundled")]
    public bool IsBundled { get; set; }

    [JsonPropertyName("commands")]
    public List<CommandCatalogItemDto> Commands { get; set; } = new();

    [JsonPropertyName("ui")]
    public UiDescriptor? Ui { get; set; }
}

public class CommandCatalogItemDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("parametersSchema")]
    public string? ParametersSchema { get; set; }

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 30;

    [JsonPropertyName("allowConcurrent")]
    public bool AllowConcurrent { get; set; }
}
