using System.Text.Json.Serialization;

namespace EzWin.Host.Identity;

public class ServerIdentity
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("serverId")]
    public string ServerId { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("protocolVersion")]
    public string ProtocolVersion { get; set; } = "v3";
}
