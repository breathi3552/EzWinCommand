using System.Text.Json.Serialization;

namespace EzWin.PluginAbstractions.Ui;

public class TextNode : UiNode
{
    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;

    [JsonPropertyName("variant")]
    public string? Variant { get; set; }
}

public class ImageNode : UiNode
{
    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("size")]
    public string? Size { get; set; }

    [JsonPropertyName("rounded")]
    public bool Rounded { get; set; }
}

public class ProgressNode : UiNode
{
    [JsonPropertyName("value")]
    public object? Value { get; set; }

    [JsonPropertyName("max")]
    public double Max { get; set; } = 100.0;

    [JsonPropertyName("label")]
    public string? Label { get; set; }
}
