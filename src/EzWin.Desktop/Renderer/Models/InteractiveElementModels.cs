using System.Text.Json;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Microsoft.UI.Xaml.Controls;

namespace EzWin.Desktop.Renderer;

public class ButtonElementModel : UiElementModel
{
    private bool _isLoading;
    private bool _isConfirming;
    private string? _label;
    private string? _icon;
    private string? _rawIconBinding;
    private string? _resolvedIcon;
    private string? _confirmText;

    public string? Label
    {
        get => _label;
        set
        {
            _label = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public string? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            if (string.IsNullOrWhiteSpace(_rawIconBinding))
            {
                _rawIconBinding = value;
            }
            if (!string.IsNullOrWhiteSpace(value) && !value.StartsWith("$state"))
            {
                _resolvedIcon = value;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public string? RawIconBinding
    {
        get => _rawIconBinding;
        set
        {
            _rawIconBinding = value;
            if (!string.IsNullOrWhiteSpace(value) && !value.StartsWith("$state"))
            {
                _resolvedIcon = value;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public string? ResolvedIcon
    {
        get => _resolvedIcon ?? (!string.IsNullOrWhiteSpace(Icon) && !Icon.StartsWith("$state") ? Icon : null);
        private set
        {
            _resolvedIcon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public string DisplayContent
    {
        get
        {
            if (IsLoading) return "Loading...";
            if (IsConfirming) return ConfirmText ?? "Confirm?";

            var symbol = SemanticIconMapper.FormatSymbol(ResolvedIcon);
            bool hasSymbol = !string.IsNullOrWhiteSpace(symbol);
            bool hasLabel = !string.IsNullOrWhiteSpace(Label);

            if (hasSymbol && hasLabel) return $"{symbol} {Label}";
            if (hasSymbol) return symbol;
            if (hasLabel) return Label!;
            return "Action";
        }
    }

    public string? Variant { get; set; }

    public string? ConfirmText
    {
        get => _confirmText;
        set
        {
            _confirmText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public string? Command { get; set; }
    public object? ExplicitArgs { get; set; }
    public string? Field { get; set; }

    public CommandExecuteHandler? Executor { get; set; }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public override bool IsEnabled
    {
        get => base.IsEnabled && !IsLoading;
        set => base.IsEnabled = value;
    }
    public bool IsConfirming
    {
        get => _isConfirming;
        set
        {
            _isConfirming = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayContent));
        }
    }
    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (!string.IsNullOrWhiteSpace(RawIconBinding))
        {
            ResolvedIcon = StatePathResolver.ResolveString(RawIconBinding, stateRoot);
            OnPropertyChanged(nameof(ResolvedIcon));
            OnPropertyChanged(nameof(DisplayContent));
        }
    }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(Button), nameof(Button), "Action", this);

    public async Task<CommandResult?> ExecuteAsync()
    {
        if (IsLoading || !IsEnabled) return null;

        if (!string.IsNullOrWhiteSpace(ConfirmText) && !IsConfirming)
        {
            IsConfirming = true;
            return null;
        }

        return await ConfirmAndExecuteAsync();
    }

    public async Task<CommandResult?> ConfirmAndExecuteAsync()
    {
        if (IsLoading || string.IsNullOrWhiteSpace(Command) || Executor == null) return null;
        IsLoading = true;
        IsConfirming = false;
        OnPropertyChanged(nameof(IsEnabled));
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

            return await Executor(PluginId, Command, payload);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEnabled));
        }
    }
}

public class InputElementModel : UiElementModel
{
    private string _currentText = string.Empty;
    private bool _isDirty;
    private string? _label;

    public string? Field { get; set; }
    public string? Label
    {
        get => _label;
        set { _label = value; OnPropertyChanged(); }
    }
    public string InputType { get; set; } = "text";
    public string? Placeholder { get; set; }
    public string? Command { get; set; }
    public string? DefaultValue { get; set; }
    public CommandExecuteHandler? Executor { get; set; }

    public bool IsDirty
    {
        get => _isDirty;
        set => _isDirty = value;
    }

    public string CurrentText
    {
        get => _currentText;
        set
        {
            if (_currentText != value)
            {
                _currentText = value;
                _isDirty = true;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Value));
            }
        }
    }

    public string Value
    {
        get => CurrentText;
        set => CurrentText = value;
    }

    public void SetInitialText(string text)
    {
        _currentText = text;
        _isDirty = false;
        OnPropertyChanged(nameof(CurrentText));
        OnPropertyChanged(nameof(Value));
    }

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (!_isDirty)
        {
            string? resolved = null;
            if (!string.IsNullOrEmpty(DefaultValue) && DefaultValue.StartsWith("$state"))
            {
                resolved = StatePathResolver.ResolveString(DefaultValue, stateRoot);
            }
            else if (!string.IsNullOrEmpty(Field))
            {
                var val = StatePathResolver.ResolveValue($"$state.{Field}", stateRoot);
                if (val != null)
                {
                    resolved = val.ToString();
                }
            }

            if (resolved == null && !string.IsNullOrEmpty(DefaultValue))
            {
                resolved = StatePathResolver.ResolveString(DefaultValue, stateRoot);
            }

            if (resolved != null && resolved != _currentText)
            {
                _currentText = resolved;
                OnPropertyChanged(nameof(CurrentText));
                OnPropertyChanged(nameof(Value));
            }
        }
    }

    public async Task<CommandResult?> SubmitAsync()
    {
        if (string.IsNullOrWhiteSpace(Command) || Executor == null) return null;

        var payload = new Dictionary<string, object?>
        {
            [Field ?? "value"] = CurrentText
        };
        var result = await Executor(PluginId, Command, payload);
        if (result == null || result.Success)
        {
            _isDirty = false;
        }
        return result;
    }

    public override DesktopUiControlDescriptor DescribeControl()
    {
        bool isPassword = string.Equals(InputType, "password", StringComparison.OrdinalIgnoreCase);
        return new DesktopUiControlDescriptor(
            isPassword ? typeof(PasswordBox) : typeof(TextBox),
            isPassword ? nameof(PasswordBox) : nameof(TextBox),
            "Input",
            this);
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

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, stateRoot);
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

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(ToggleSwitch), nameof(ToggleSwitch), "Input", this);

    public async Task<CommandResult?> ToggleAsync(bool newValue)
    {
        var previous = IsChecked;
        IsChecked = newValue;
        if (!string.IsNullOrWhiteSpace(Command) && Executor != null)
        {
            var payload = new Dictionary<string, object?>
            {
                [Field ?? "value"] = newValue
            };
            try
            {
                var result = await Executor(PluginId, Command, payload);
                if (result == null || !result.Success)
                {
                    IsChecked = previous; // Rollback
                }
                return result;
            }
            catch
            {
                IsChecked = previous; // Rollback
                throw;
            }
        }
        return null;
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

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        // 1. Dynamic options binding
        if (!string.IsNullOrWhiteSpace(OptionsBinding) && OptionsBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(OptionsBinding, stateRoot);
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
            var val = StatePathResolver.ResolveValue(RawValueBinding, stateRoot);
            SelectedValue = val?.ToString();
        }
    }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(ComboBox), nameof(ComboBox), "Input", this);

    public async Task<CommandResult?> SelectAsync(string value)
    {
        var previous = SelectedValue;
        SelectedValue = value;
        if (!string.IsNullOrWhiteSpace(Command) && Executor != null)
        {
            var payload = new Dictionary<string, object?>
            {
                [Field ?? "value"] = value
            };
            try
            {
                var result = await Executor(PluginId, Command, payload);
                if (result == null || !result.Success)
                {
                    SelectedValue = previous; // Rollback
                }
                return result;
            }
            catch
            {
                SelectedValue = previous; // Rollback
                throw;
            }
        }
        return null;
    }
}

public class SliderElementModel : UiElementModel
{
    private double _currentValue;
    private double _authoritativeValue;
    private bool _isDragging;
    private string? _unit;
    private readonly object _coalesceLock = new();
    private bool _isCommandInFlight;
    private double? _pendingTargetValue;
    private DateTimeOffset _lastSentAt = DateTimeOffset.MinValue;
    public string? Field { get; set; }
    public string? Label { get; set; }
    public string? Command { get; set; }
    public string? RawValueBinding { get; set; }
    public double Min { get; set; } = 0.0;
    public double Max { get; set; } = 100.0;
    public double Step { get; set; } = 1.0;

    public bool IsIntegerStep => Math.Abs(Step - Math.Round(Step)) < 1e-9 && Math.Abs(Min - Math.Round(Min)) < 1e-9;
    public string? Unit
    {
        get => _unit;
        set
        {
            _unit = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedValueText));
        }
    }

    public CommandExecuteHandler? Executor { get; set; }

    public string FormattedValueText => $"{Math.Round(CurrentValue, 2):0.##}{Unit ?? string.Empty}";

    public double CurrentValue
    {
        get => _currentValue;
        set
        {
            _currentValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedValueText));
        }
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

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, stateRoot);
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

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(Microsoft.UI.Xaml.Controls.Slider), nameof(Microsoft.UI.Xaml.Controls.Slider), "Input", this);

    public void OnDragStart()
    {
        IsDragging = true;
    }

    public void OnDragDelta(double newValue)
    {
        CurrentValue = newValue;
        var now = DateTimeOffset.UtcNow;
        if (now - _lastSentAt >= TimeSpan.FromMilliseconds(100))
        {
            _lastSentAt = now;
            _ = SubmitValueAsync(newValue);
        }
        else
        {
            lock (_coalesceLock)
            {
                _pendingTargetValue = newValue;
            }
        }
    }

    public async Task<CommandResult?> OnDragEndAsync(double? finalValue = null)
    {
        IsDragging = false;
        var val = finalValue ?? CurrentValue;
        _lastSentAt = DateTimeOffset.UtcNow;
        return await SubmitValueAsync(val);
    }


    public async Task<CommandResult?> SubmitValueAsync(double targetValue)
    {
        CurrentValue = targetValue;

        lock (_coalesceLock)
        {
            if (_isCommandInFlight)
            {
                _pendingTargetValue = targetValue;
                return null;
            }
            _isCommandInFlight = true;
        }

        CommandResult? lastResult = null;
        try
        {
            double currentToSend = targetValue;
            while (true)
            {
                lastResult = await SendValueCommandAsync(currentToSend);
                if (lastResult != null && !lastResult.Success)
                {
                    CurrentValue = AuthoritativeValue;
                    break;
                }

                double nextToSend;
                lock (_coalesceLock)
                {
                    if (_pendingTargetValue.HasValue)
                    {
                        nextToSend = _pendingTargetValue.Value;
                        _pendingTargetValue = null;
                    }
                    else
                    {
                        break;
                    }
                }
                currentToSend = nextToSend;
            }
        }
        finally
        {
            lock (_coalesceLock)
            {
                _isCommandInFlight = false;
            }
        }

        return lastResult;
    }

    private async Task<CommandResult?> SendValueCommandAsync(double value)
    {
        if (string.IsNullOrWhiteSpace(Command) || Executor == null) return null;

        object valToSend = IsIntegerStep ? (object)(int)Math.Round(value) : (object)value;
        var payload = new Dictionary<string, object?>
        {
            [Field ?? "value"] = valToSend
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
