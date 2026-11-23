using System.Text.Json.Serialization;

namespace EzWin.PluginAbstractions.Ui;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SectionNode), "Section")]
[JsonDerivedType(typeof(RowNode), "Row")]
[JsonDerivedType(typeof(ColumnNode), "Column")]
[JsonDerivedType(typeof(TextNode), "Text")]
[JsonDerivedType(typeof(ImageNode), "Image")]
[JsonDerivedType(typeof(ProgressNode), "Progress")]
[JsonDerivedType(typeof(ButtonNode), "Button")]
[JsonDerivedType(typeof(InputNode), "Input")]
[JsonDerivedType(typeof(SwitchNode), "Switch")]
[JsonDerivedType(typeof(SelectNode), "Select")]
[JsonDerivedType(typeof(SliderNode), "Slider")]
public abstract class UiNode
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("visibleWhen")]
    public string? VisibleWhen { get; set; }
}

public class UiDescriptor
{
    [JsonPropertyName("root")]
    public UiNode? Root { get; set; }
}
