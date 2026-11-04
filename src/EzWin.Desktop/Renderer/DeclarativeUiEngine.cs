using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;

namespace EzWin.Desktop.Renderer;

public delegate Task<CommandResult> CommandExecuteHandler(string pluginId, string commandId, object? args);

#region StatePathResolver

public static class StatePathResolver
{
    private static readonly Regex StateTemplateRegex = new(@"\$state(\.[a-zA-Z0-9_]+)+", RegexOptions.Compiled);

    public static object? ResolveValue(string path, JsonElement state)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("$state"))
        {
            return path;
        }

        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // segments[0] is "$state"
        var current = state;

        for (int i = 1; i < segments.Length; i++)
        {
            var propName = segments[i];
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(propName, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.TryGetInt64(out var l) ? l : current.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => current
        };
    }

    public static string ResolveTemplate(string template, JsonElement state)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("$state"))
        {
            return template;
        }

        return StateTemplateRegex.Replace(template, match =>
        {
            var val = ResolveValue(match.Value, state);
            return val?.ToString() ?? string.Empty;
        });
    }
}

#endregion

#region UI Element Models

public abstract class UiElementModel : INotifyPropertyChanged
{
    public string? Id { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public UiContainerElementModel? ParentContainer { get; internal set; }

    public abstract void UpdateState(JsonElement state);

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public abstract class UiContainerElementModel : UiElementModel
{
    public List<UiElementModel> Children { get; } = new();

    public override void UpdateState(JsonElement state)
    {
        foreach (var child in Children)
        {
            child.UpdateState(state);
        }
    }

    public T? FindDescendant<T>(Func<T, bool>? predicate = null) where T : UiElementModel
    {
        foreach (var child in Children)
        {
            if (child is T match && (predicate == null || predicate(match)))
            {
                return match;
            }
            if (child is UiContainerElementModel container)
            {
                var nested = container.FindDescendant(predicate);
                if (nested != null) return nested;
            }
        }
        return null;
    }

    public void CollectFields(Dictionary<string, object?> target)
    {
        foreach (var child in Children)
        {
            switch (child)
            {
                case InputElementModel input when !string.IsNullOrWhiteSpace(input.Field):
                    target[input.Field] = input.CurrentText;
                    break;
                case SelectElementModel select when !string.IsNullOrWhiteSpace(select.Field):
                    target[select.Field] = select.SelectedValue;
                    break;
                case SwitchElementModel sw when !string.IsNullOrWhiteSpace(sw.Field):
                    target[sw.Field] = sw.IsChecked;
                    break;
                case SliderElementModel sl when !string.IsNullOrWhiteSpace(sl.Field):
                    target[sl.Field] = sl.CurrentValue;
                    break;
                case UiContainerElementModel container:
                    container.CollectFields(target);
                    break;
            }
        }
    }
}

public class SectionElementModel : UiContainerElementModel
{
    private bool _isCollapsed;
    public string? Title { get; set; }
    public bool Collapsible { get; set; }

    public bool IsCollapsed
    {
        get => _isCollapsed;
        set { _isCollapsed = value; OnPropertyChanged(); }
    }

    public void ToggleCollapse()
    {
        if (Collapsible)
        {
            IsCollapsed = !IsCollapsed;
        }
    }
}

public class RowElementModel : UiContainerElementModel
{
    public string? Justify { get; set; }
    public string? Align { get; set; }
    public string? Gap { get; set; }
}

public class ColumnElementModel : UiContainerElementModel
{
    public string? Justify { get; set; }
    public string? Align { get; set; }
    public string? Gap { get; set; }
}

public class TextElementModel : UiElementModel
{
    private string _rawTemplate = string.Empty;
    private string _resolvedText = string.Empty;
    public string? Variant { get; set; }

    public string RawTemplate
    {
        get => _rawTemplate;
        set { _rawTemplate = value; OnPropertyChanged(); }
    }

    public string ResolvedText
    {
        get => _resolvedText;
        set { _resolvedText = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state)
    {
        ResolvedText = StatePathResolver.ResolveTemplate(RawTemplate, state);
    }
}

public class ImageElementModel : UiElementModel
{
    private string? _rawSource;
    private string? _resolvedSource;

    public string? RawSource
    {
        get => _rawSource;
        set { _rawSource = value; OnPropertyChanged(); }
    }

    public string? ResolvedSource
    {
        get => _resolvedSource;
        set { _resolvedSource = value; OnPropertyChanged(); }
    }

    public string? Icon { get; set; }
    public string? Size { get; set; }
    public bool Rounded { get; set; }

    public override void UpdateState(JsonElement state)
    {
        if (RawSource != null && RawSource.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawSource, state);
            ResolvedSource = val?.ToString();
        }
        else
        {
            ResolvedSource = RawSource;
        }
    }
}

public class ProgressElementModel : UiElementModel
{
    private object? _rawVal;
    private double _resolvedValue;
    private string? _rawLabel;
    private string? _resolvedLabel;

    public object? RawValue
    {
        get => _rawVal;
        set { _rawVal = value; OnPropertyChanged(); }
    }

    public double ResolvedValue
    {
        get => _resolvedValue;
        set { _resolvedValue = value; OnPropertyChanged(); }
    }

    public double Max { get; set; } = 100.0;

    public string? RawLabel
    {
        get => _rawLabel;
        set { _rawLabel = value; OnPropertyChanged(); }
    }

    public string? ResolvedLabel
    {
        get => _resolvedLabel;
        set { _resolvedLabel = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state)
    {
        if (RawValue is string s && s.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(s, state);
            if (val != null && double.TryParse(val.ToString(), out var parsed))
            {
                ResolvedValue = parsed;
            }
        }
        else if (RawValue != null && double.TryParse(RawValue.ToString(), out var parsed))
        {
            ResolvedValue = parsed;
        }

        if (!string.IsNullOrEmpty(RawLabel))
        {
            ResolvedLabel = StatePathResolver.ResolveTemplate(RawLabel, state);
        }
    }
}

public class ButtonElementModel : UiElementModel
{
    private bool _isLoading;
    private bool _isEnabled = true;
    private bool _isConfirming;

    public string? Label { get; set; }
    public string? Icon { get; set; }
    public string? Variant { get; set; }
    public string? ConfirmText { get; set; }
    public string? Command { get; set; }
    public object? ExplicitArgs { get; set; }
    public string? Field { get; set; }

    public CommandExecuteHandler? Executor { get; set; }

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { _isEnabled = value; OnPropertyChanged(); }
    }

    public bool IsConfirming
    {
        get => _isConfirming;
        set { _isConfirming = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state) { }

    public async Task ExecuteAsync()
    {
        if (IsLoading || !IsEnabled) return;

        if (!string.IsNullOrWhiteSpace(ConfirmText) && !IsConfirming)
        {
            IsConfirming = true;
            return;
        }

        await ConfirmAndExecuteAsync();
    }

    public async Task ConfirmAndExecuteAsync()
    {
        if (IsLoading || string.IsNullOrWhiteSpace(Command) || Executor == null) return;

        IsLoading = true;
        IsEnabled = false;
        IsConfirming = false;

        try
        {
            object? payload = ExplicitArgs;
            if (payload == null)
            {
                // Multi-field composite parameter gathering
                var container = ParentContainer;
                if (container != null)
                {
                    var dict = new Dictionary<string, object?>();
                    container.CollectFields(dict);
                    if (dict.Count > 0)
                    {
                        payload = dict;
                    }
                }
            }

            await Executor(PluginId, Command, payload);
        }
        finally
        {
            IsLoading = false;
            IsEnabled = true;
        }
    }
}

public class InputElementModel : UiElementModel
{
    private string _currentText = string.Empty;

    public string? Field { get; set; }
    public string InputType { get; set; } = "text";
    public string? Placeholder { get; set; }
    public string? Command { get; set; }
    public CommandExecuteHandler? Executor { get; set; }

    public string CurrentText
    {
        get => _currentText;
        set { _currentText = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state) { }

    public async Task SubmitAsync()
    {
        if (string.IsNullOrWhiteSpace(Command) || Executor == null) return;

        var payload = new Dictionary<string, object?>
        {
            [Field ?? "value"] = CurrentText
        };
        await Executor(PluginId, Command, payload);
    }
}

public class SwitchElementModel : UiElementModel
{
    private bool _isChecked;
    private string? _rawValBinding;

    public string? Field { get; set; }
    public string? Label { get; set; }
    public string? Command { get; set; }
    public CommandExecuteHandler? Executor { get; set; }

    public string? RawValueBinding
    {
        get => _rawValBinding;
        set { _rawValBinding = value; OnPropertyChanged(); }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state)
    {
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, state);
            if (val is bool b)
            {
                IsChecked = b;
            }
            else if (val != null && bool.TryParse(val.ToString(), out var pb))
            {
                IsChecked = pb;
            }
        }
    }

    public async Task ToggleAsync(bool newValue)
    {
        IsChecked = newValue;
        if (!string.IsNullOrWhiteSpace(Command) && Executor != null)
        {
            var payload = new Dictionary<string, object?>
            {
                [Field ?? "value"] = newValue
            };
            await Executor(PluginId, Command, payload);
        }
    }
}

public class SelectElementModel : UiElementModel
{
    private string? _selectedValue;
    private string? _rawValBinding;

    public string? Field { get; set; }
    public string? Label { get; set; }
    public string? Command { get; set; }
    public string? OptionsBinding { get; set; }
    public List<SelectOption> Options { get; set; } = new();
    public CommandExecuteHandler? Executor { get; set; }

    public string? RawValueBinding
    {
        get => _rawValBinding;
        set { _rawValBinding = value; OnPropertyChanged(); }
    }

    public string? SelectedValue
    {
        get => _selectedValue;
        set { _selectedValue = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state)
    {
        // 1. Dynamic options binding
        if (!string.IsNullOrWhiteSpace(OptionsBinding) && OptionsBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(OptionsBinding, state);
            if (val is JsonElement elem && elem.ValueKind == JsonValueKind.Array)
            {
                var list = new List<SelectOption>();
                foreach (var item in elem.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        var optVal = item.TryGetProperty("id", out var idProp) ? idProp.GetString()
                            : item.TryGetProperty("value", out var vProp) ? vProp.GetString() : item.ToString();
                        var optLabel = item.TryGetProperty("name", out var nProp) ? nProp.GetString()
                            : item.TryGetProperty("label", out var lProp) ? lProp.GetString() : optVal;

                        list.Add(new SelectOption { Value = optVal ?? string.Empty, Label = optLabel ?? string.Empty });
                    }
                    else
                    {
                        var s = item.ToString();
                        list.Add(new SelectOption { Value = s, Label = s });
                    }
                }
                Options = list;
                OnPropertyChanged(nameof(Options));
            }
        }

        // 2. Selected value binding
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, state);
            SelectedValue = val?.ToString();
        }
    }

    public async Task SelectAsync(string value)
    {
        SelectedValue = value;
        if (!string.IsNullOrWhiteSpace(Command) && Executor != null)
        {
            var payload = new Dictionary<string, object?>
            {
                [Field ?? "value"] = value
            };
            await Executor(PluginId, Command, payload);
        }
    }
}

public class SliderElementModel : UiElementModel
{
    private double _currentValue;
    private double _authoritativeValue;
    private bool _isDragging;
    private DateTimeOffset _lastSentAt = DateTimeOffset.MinValue;
    private double? _pendingThrottledValue;
    private CancellationTokenSource? _throttleCts;

    public string? Field { get; set; }
    public string? Label { get; set; }
    public string? Command { get; set; }
    public string? RawValueBinding { get; set; }
    public double Min { get; set; } = 0.0;
    public double Max { get; set; } = 100.0;
    public double Step { get; set; } = 1.0;
    public string? Unit { get; set; }
    public CommandExecuteHandler? Executor { get; set; }

    public double CurrentValue
    {
        get => _currentValue;
        set { _currentValue = value; OnPropertyChanged(); }
    }

    public double AuthoritativeValue
    {
        get => _authoritativeValue;
        set { _authoritativeValue = value; OnPropertyChanged(); }
    }

    public bool IsDragging
    {
        get => _isDragging;
        set { _isDragging = value; OnPropertyChanged(); }
    }

    public override void UpdateState(JsonElement state)
    {
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, state);
            if (val != null && double.TryParse(val.ToString(), out var d))
            {
                AuthoritativeValue = d;
                // External push jump suppression during dragging (SYS-06/AUDIO-06)
                if (!IsDragging)
                {
                    CurrentValue = d;
                }
            }
        }
    }

    public void OnDragStart()
    {
        IsDragging = true;
    }

    public void OnDragDelta(double newValue)
    {
        CurrentValue = newValue;

        // Throttling: send at most once per 100ms
        var now = DateTimeOffset.UtcNow;
        if (now - _lastSentAt >= TimeSpan.FromMilliseconds(100))
        {
            _lastSentAt = now;
            _ = SendValueCommandAsync(newValue);
        }
        else
        {
            _pendingThrottledValue = newValue;
            SchedulePendingSend();
        }
    }

    private void SchedulePendingSend()
    {
        _throttleCts?.Cancel();
        _throttleCts = new CancellationTokenSource();
        var token = _throttleCts.Token;

        _ = Task.Delay(100, token).ContinueWith(async t =>
        {
            if (t.IsCompletedSuccessfully && !token.IsCancellationRequested && _pendingThrottledValue.HasValue)
            {
                var val = _pendingThrottledValue.Value;
                _pendingThrottledValue = null;
                _lastSentAt = DateTimeOffset.UtcNow;
                await SendValueCommandAsync(val);
            }
        }, TaskScheduler.Default);
    }

    public async Task OnDragEndAsync(double? finalValue = null)
    {
        _throttleCts?.Cancel();
        IsDragging = false;

        var val = finalValue ?? _pendingThrottledValue ?? CurrentValue;
        _pendingThrottledValue = null;
        _lastSentAt = DateTimeOffset.UtcNow;

        var result = await SendValueCommandAsync(val);
        if (result != null && !result.Success)
        {
            // Auto rollback to authoritative value on failure (AUDIO-05)
            CurrentValue = AuthoritativeValue;
        }
    }

    private async Task<CommandResult?> SendValueCommandAsync(double value)
    {
        if (string.IsNullOrWhiteSpace(Command) || Executor == null) return null;

        var payload = new Dictionary<string, object?>
        {
            [Field ?? "value"] = value
        };

        try
        {
            return await Executor(PluginId, Command, payload);
        }
        catch
        {
            CurrentValue = AuthoritativeValue;
            return CommandResult.Fail("COMMAND_ERROR", "Failed to dispatch slider command.");
        }
    }
}

#endregion

#region DeclarativeUiEngine

public class DeclarativeUiEngine
{
    public UiElementModel BuildElement(
        UiNode node,
        string pluginId,
        JsonElement initialState,
        CommandExecuteHandler executor)
    {
        var model = ConvertNode(node, pluginId, executor);
        model.UpdateState(initialState);
        return model;
    }

    private UiElementModel ConvertNode(
        UiNode node,
        string pluginId,
        CommandExecuteHandler executor)
    {
        switch (node)
        {
            case SectionNode section:
            {
                var m = new SectionElementModel
                {
                    Id = section.Id,
                    PluginId = pluginId,
                    Title = section.Title,
                    Collapsible = section.Collapsible,
                    IsCollapsed = section.Collapsed
                };
                foreach (var childNode in section.Children)
                {
                    var childModel = ConvertNode(childNode, pluginId, executor);
                    childModel.ParentContainer = m;
                    m.Children.Add(childModel);
                }
                return m;
            }
            case RowNode row:
            {
                var m = new RowElementModel
                {
                    Id = row.Id,
                    PluginId = pluginId,
                    Justify = row.Justify,
                    Align = row.Align,
                    Gap = row.Gap
                };
                foreach (var childNode in row.Children)
                {
                    var childModel = ConvertNode(childNode, pluginId, executor);
                    childModel.ParentContainer = m;
                    m.Children.Add(childModel);
                }
                return m;
            }
            case ColumnNode col:
            {
                var m = new ColumnElementModel
                {
                    Id = col.Id,
                    PluginId = pluginId,
                    Justify = col.Justify,
                    Align = col.Align,
                    Gap = col.Gap
                };
                foreach (var childNode in col.Children)
                {
                    var childModel = ConvertNode(childNode, pluginId, executor);
                    childModel.ParentContainer = m;
                    m.Children.Add(childModel);
                }
                return m;
            }
            case TextNode text:
            {
                return new TextElementModel
                {
                    Id = text.Id,
                    PluginId = pluginId,
                    RawTemplate = text.Value,
                    Variant = text.Variant
                };
            }
            case ImageNode img:
            {
                return new ImageElementModel
                {
                    Id = img.Id,
                    PluginId = pluginId,
                    RawSource = img.Source,
                    Icon = img.Icon,
                    Size = img.Size,
                    Rounded = img.Rounded
                };
            }
            case ProgressNode prog:
            {
                return new ProgressElementModel
                {
                    Id = prog.Id,
                    PluginId = pluginId,
                    RawValue = prog.Value,
                    Max = prog.Max,
                    RawLabel = prog.Label
                };
            }
            case ButtonNode btn:
            {
                return new ButtonElementModel
                {
                    Id = btn.Id,
                    PluginId = pluginId,
                    Label = btn.Label,
                    Icon = btn.Icon,
                    Variant = btn.Variant,
                    ConfirmText = btn.ConfirmText,
                    Command = btn.Command,
                    ExplicitArgs = btn.Args,
                    Field = btn.Field,
                    Executor = executor
                };
            }
            case InputNode inp:
            {
                return new InputElementModel
                {
                    Id = inp.Id,
                    PluginId = pluginId,
                    Field = inp.Field,
                    InputType = inp.InputType,
                    Placeholder = inp.Placeholder,
                    CurrentText = inp.DefaultValue?.ToString() ?? string.Empty,
                    Command = inp.Command,
                    Executor = executor
                };
            }
            case SwitchNode sw:
            {
                var m = new SwitchElementModel
                {
                    Id = sw.Id,
                    PluginId = pluginId,
                    Field = sw.Field,
                    Label = sw.Label,
                    Command = sw.Command,
                    Executor = executor
                };
                if (sw.Value is string s) m.RawValueBinding = s;
                else if (sw.Value is bool b) m.IsChecked = b;
                return m;
            }
            case SelectNode sel:
            {
                var m = new SelectElementModel
                {
                    Id = sel.Id,
                    PluginId = pluginId,
                    Field = sel.Field,
                    Label = sel.Label,
                    Command = sel.Command,
                    OptionsBinding = sel.OptionsBinding,
                    Options = sel.Options != null ? new List<SelectOption>(sel.Options) : new(),
                    Executor = executor
                };
                if (sel.Value is string s) m.RawValueBinding = s;
                return m;
            }
            case SliderNode sl:
            {
                var m = new SliderElementModel
                {
                    Id = sl.Id,
                    PluginId = pluginId,
                    Field = sl.Field,
                    Label = sl.Label,
                    Command = sl.Command,
                    Min = sl.Min,
                    Max = sl.Max,
                    Step = sl.Step,
                    Unit = sl.Unit,
                    Executor = executor
                };
                if (sl.Value is string s) m.RawValueBinding = s;
                else if (sl.Value != null && double.TryParse(sl.Value.ToString(), out var num))
                {
                    m.CurrentValue = num;
                    m.AuthoritativeValue = num;
                }
                return m;
            }
            default:
                return new TextElementModel
                {
                    PluginId = pluginId,
                    RawTemplate = $"[Unsupported component '{node?.GetType().Name}']"
                };
        }
    }

    #region WPF Control Factory

    public static FrameworkElement CreateWpfElement(UiElementModel model)
    {
        return model switch
        {
            SectionElementModel sec => CreateWpfSection(sec),
            RowElementModel row => CreateWpfRow(row),
            ColumnElementModel col => CreateWpfColumn(col),
            TextElementModel txt => CreateWpfText(txt),
            ImageElementModel img => CreateWpfImage(img),
            ProgressElementModel prog => CreateWpfProgress(prog),
            ButtonElementModel btn => CreateWpfButton(btn),
            InputElementModel inp => CreateWpfInput(inp),
            SwitchElementModel sw => CreateWpfSwitch(sw),
            SelectElementModel sel => CreateWpfSelect(sel),
            SliderElementModel sl => CreateWpfSlider(sl),
            _ => new TextBlock { Text = "[Unknown UI Element]" }
        };
    }

    private static FrameworkElement CreateWpfSection(SectionElementModel model)
    {
        var container = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        foreach (var child in model.Children)
        {
            container.Children.Add(CreateWpfElement(child));
        }

        if (model.Collapsible)
        {
            var expander = new Expander
            {
                Header = model.Title ?? "Section",
                IsExpanded = !model.IsCollapsed,
                Content = container,
                Margin = new Thickness(0, 4, 0, 4)
            };
            expander.Expanded += (_, _) => model.IsCollapsed = false;
            expander.Collapsed += (_, _) => model.IsCollapsed = true;
            return expander;
        }

        var group = new GroupBox
        {
            Header = model.Title,
            Content = container,
            Margin = new Thickness(0, 4, 0, 4)
        };
        return group;
    }

    private static FrameworkElement CreateWpfRow(RowElementModel model)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 4)
        };
        foreach (var child in model.Children)
        {
            var element = CreateWpfElement(child);
            element.Margin = new Thickness(4, 0, 4, 0);
            panel.Children.Add(element);
        }
        return panel;
    }

    private static FrameworkElement CreateWpfColumn(ColumnElementModel model)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(0, 4, 0, 4)
        };
        foreach (var child in model.Children)
        {
            var element = CreateWpfElement(child);
            element.Margin = new Thickness(0, 4, 0, 4);
            panel.Children.Add(element);
        }
        return panel;
    }

    private static FrameworkElement CreateWpfText(TextElementModel model)
    {
        var tb = new TextBlock
        {
            Text = model.ResolvedText,
            Margin = new Thickness(0, 2, 0, 2)
        };
        if (model.Variant == "title") tb.FontSize = 18;
        else if (model.Variant == "subtitle") tb.FontSize = 14;
        else if (model.Variant == "caption") tb.FontSize = 10;

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedText))
            {
                tb.Dispatcher.Invoke(() => tb.Text = model.ResolvedText);
            }
        };
        return tb;
    }

    private static FrameworkElement CreateWpfImage(ImageElementModel model)
    {
        var image = new Image
        {
            Width = 64,
            Height = 64,
            Margin = new Thickness(4)
        };
        return image;
    }

    private static FrameworkElement CreateWpfProgress(ProgressElementModel model)
    {
        var pb = new ProgressBar
        {
            Maximum = model.Max,
            Value = model.ResolvedValue,
            Height = 16,
            Margin = new Thickness(0, 4, 0, 4)
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedValue))
            {
                pb.Dispatcher.Invoke(() => pb.Value = model.ResolvedValue);
            }
        };
        return pb;
    }

    private static FrameworkElement CreateWpfButton(ButtonElementModel model)
    {
        var btn = new Button
        {
            Content = model.Label ?? "Action",
            IsEnabled = model.IsEnabled && !model.IsLoading,
            Margin = new Thickness(4),
            Padding = new Thickness(8, 4, 8, 4)
        };
        btn.Click += async (_, _) => await model.ExecuteAsync();

        model.PropertyChanged += (_, e) =>
        {
            btn.Dispatcher.Invoke(() =>
            {
                if (model.IsLoading)
                {
                    btn.Content = "Loading...";
                    btn.IsEnabled = false;
                }
                else if (model.IsConfirming)
                {
                    btn.Content = model.ConfirmText ?? "Confirm?";
                    btn.IsEnabled = true;
                }
                else
                {
                    btn.Content = model.Label ?? "Action";
                    btn.IsEnabled = model.IsEnabled;
                }
            });
        };
        return btn;
    }

    private static FrameworkElement CreateWpfInput(InputElementModel model)
    {
        var tb = new TextBox
        {
            Text = model.CurrentText,
            Margin = new Thickness(4),
            MinWidth = 120
        };
        tb.TextChanged += (_, _) => model.CurrentText = tb.Text;
        return tb;
    }

    private static FrameworkElement CreateWpfSwitch(SwitchElementModel model)
    {
        var cb = new CheckBox
        {
            Content = model.Label,
            IsChecked = model.IsChecked,
            Margin = new Thickness(4)
        };
        cb.Checked += async (_, _) => await model.ToggleAsync(true);
        cb.Unchecked += async (_, _) => await model.ToggleAsync(false);

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.IsChecked))
            {
                cb.Dispatcher.Invoke(() => cb.IsChecked = model.IsChecked);
            }
        };
        return cb;
    }

    private static FrameworkElement CreateWpfSelect(SelectElementModel model)
    {
        var combo = new ComboBox
        {
            DisplayMemberPath = "Label",
            SelectedValuePath = "Value",
            ItemsSource = model.Options,
            SelectedValue = model.SelectedValue,
            Margin = new Thickness(4),
            MinWidth = 140
        };
        combo.SelectionChanged += async (_, _) =>
        {
            if (combo.SelectedValue is string val && val != model.SelectedValue)
            {
                await model.SelectAsync(val);
            }
        };

        model.PropertyChanged += (_, e) =>
        {
            combo.Dispatcher.Invoke(() =>
            {
                if (e.PropertyName == nameof(model.Options))
                {
                    combo.ItemsSource = null;
                    combo.ItemsSource = model.Options;
                }
                if (e.PropertyName == nameof(model.SelectedValue))
                {
                    combo.SelectedValue = model.SelectedValue;
                }
            });
        };
        return combo;
    }

    private static FrameworkElement CreateWpfSlider(SliderElementModel model)
    {
        var slider = new Slider
        {
            Minimum = model.Min,
            Maximum = model.Max,
            SmallChange = model.Step,
            LargeChange = model.Step * 5,
            Value = model.CurrentValue,
            Margin = new Thickness(4),
            MinWidth = 160
        };

        slider.ValueChanged += (_, e) =>
        {
            if (slider.IsMouseCaptureWithin)
            {
                model.OnDragDelta(e.NewValue);
            }
        };

        slider.PreviewMouseDown += (_, _) => model.OnDragStart();
        slider.PreviewMouseUp += async (_, _) => await model.OnDragEndAsync(slider.Value);

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.CurrentValue) && !model.IsDragging)
            {
                slider.Dispatcher.Invoke(() => slider.Value = model.CurrentValue);
            }
        };
        return slider;
    }

    #endregion
}

#endregion
