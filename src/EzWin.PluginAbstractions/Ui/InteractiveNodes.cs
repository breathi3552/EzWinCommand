using System.Text.Json.Serialization;

namespace EzWin.PluginAbstractions.Ui;

public class ButtonNode : UiNode
{
    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("variant")]
    public string? Variant { get; set; }

    [JsonPropertyName("confirmText")]
    public string? ConfirmText { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("args")]
    public object? Args { get; set; }

    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("enabledWhen")]
    public string? EnabledWhen { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }
}

public class InputNode : UiNode
{
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("inputType")]
    public string InputType { get; set; } = "text";

    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; set; }

    [JsonPropertyName("defaultValue")]
    public object? DefaultValue { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("enabledWhen")]
    public string? EnabledWhen { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }
}

public class SwitchNode : UiNode
{
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("value")]
    public object? Value { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("enabledWhen")]
    public string? EnabledWhen { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }
}

public class SelectOption
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;
}

public class SelectNode : UiNode
{
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("value")]
    public object? Value { get; set; }

    [JsonPropertyName("options")]
    public List<SelectOption>? Options { get; set; }

    [JsonPropertyName("optionsBinding")]
    public string? OptionsBinding { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("enabledWhen")]
    public string? EnabledWhen { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }
}

public class SliderNode : UiNode
{
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("value")]
    public object? Value { get; set; }

    [JsonPropertyName("min")]
    public double Min { get; set; } = 0.0;

    [JsonPropertyName("max")]
    public double Max { get; set; } = 100.0;

    [JsonPropertyName("step")]
    public double Step { get; set; } = 1.0;

    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("enabledWhen")]
    public string? EnabledWhen { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }
}
