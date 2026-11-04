using System.Text.Json.Serialization;

namespace EzWin.PluginAbstractions.Ui;

public class SectionNode : UiNode
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("collapsible")]
    public bool Collapsible { get; set; }

    [JsonPropertyName("collapsed")]
    public bool Collapsed { get; set; }

    [JsonPropertyName("children")]
    public List<UiNode> Children { get; set; } = new();
}

public class RowNode : UiNode
{
    [JsonPropertyName("justify")]
    public string? Justify { get; set; }

    [JsonPropertyName("align")]
    public string? Align { get; set; }

    [JsonPropertyName("gap")]
    public string? Gap { get; set; }

    [JsonPropertyName("children")]
    public List<UiNode> Children { get; set; } = new();
}

public class ColumnNode : UiNode
{
    [JsonPropertyName("justify")]
    public string? Justify { get; set; }

    [JsonPropertyName("align")]
    public string? Align { get; set; }

    [JsonPropertyName("gap")]
    public string? Gap { get; set; }

    [JsonPropertyName("children")]
    public List<UiNode> Children { get; set; } = new();
}
