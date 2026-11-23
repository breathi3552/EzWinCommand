using System.Text.Json.Serialization;

namespace EzWin.Protocol;

public class StateSnapshotResponse
{
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    [JsonPropertyName("states")]
    public Dictionary<string, object> States { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class StateChangedEvent
{
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    [JsonPropertyName("pluginId")]
    public string PluginId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public object? State { get; set; }
}

public class CatalogChangedEvent
{
    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [JsonPropertyName("pluginId")]
    public string? PluginId { get; set; }
}
