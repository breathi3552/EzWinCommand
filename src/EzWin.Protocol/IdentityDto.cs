using System.Text.Json.Serialization;

namespace EzWin.Protocol;

public class ServerIdentityResponse
{
    [JsonPropertyName("serverId")]
    public string ServerId { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("protocolVersion")]
    public string ProtocolVersion { get; set; } = "v3";

    [JsonPropertyName("port")]
    public int? Port { get; set; }

    [JsonPropertyName("addresses")]
    public List<string> Addresses { get; set; } = new();
}
