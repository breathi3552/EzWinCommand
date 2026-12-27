using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;

namespace EzWin.Desktop.Renderer;

public class ButtonElementModel : UiElementModel
{
    private bool _isLoading;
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

    public async Task<CommandResult?> ConfirmAndExecuteAsync()
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(Command) || Executor == null) return null;
        IsLoading = true;
        OnPropertyChanged(nameof(IsEnabled));
        try
        {
            object? payload = ExplicitArgs;
            if (ParentContainer is { } container &&
                (payload is null or JsonElement { ValueKind: JsonValueKind.Object }))
            {
                var fields = new Dictionary<string, object?>();
                if (!container.CollectFields(fields)) return null;
                if (fields.Count > 0)
                {
                    // 同名字段以插件声明的固定参数为准。
                    if (payload is JsonElement args)
                        foreach (var arg in args.EnumerateObject()) fields[arg.Name] = arg.Value;
                    payload = fields;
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
    private bool _isSubmitting;
    private string? _validationError;

    public string? ValidationError
    {
        get => _validationError;
        private set { _validationError = value; OnPropertyChanged(); }
    }

    public override bool IsEnabled
    {
        get => base.IsEnabled && !_isSubmitting;
        set => base.IsEnabled = value;
    }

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
                if (_validationError != null) ValidationError = null;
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

    internal bool TryGetArgument(out object? value)
    {
        if (!string.Equals(InputType, "number", StringComparison.OrdinalIgnoreCase))
        {
            value = CurrentText;
            return true;
        }
        if (double.TryParse(CurrentText, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) && double.IsFinite(number))
        {
            value = number == Math.Truncate(number) && number >= int.MinValue && number <= int.MaxValue ? (object)(int)number : number;
            return true;
        }
        ValidationError = "请输入有效数字。";
        value = null;
        return false;
    }

    public async Task<CommandResult?> SubmitAsync()
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(Command) || Executor == null || !TryGetArgument(out var value)) return null;
        _isSubmitting = true;
        OnPropertyChanged(nameof(IsEnabled));
        try
        {
            var result = await Executor(PluginId, Command, new Dictionary<string, object?> { [Field ?? "value"] = value });
            if (result.Success) _isDirty = false;
            return result;
        }
        finally
        {
            _isSubmitting = false;
            OnPropertyChanged(nameof(IsEnabled));
        }
    }
}

public class SwitchElementModel : UiElementModel
{
    private bool _isChecked;
    private string? _rawValBinding;
    private bool _isSubmitting;
    private int _stateVersion;

    public override bool IsEnabled
    {
        get => base.IsEnabled && !_isSubmitting;
        set => base.IsEnabled = value;
    }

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
            if (val is bool b || bool.TryParse(val?.ToString(), out b))
            {
                _stateVersion++;
                IsChecked = b;
            }
        }
    }

    public async Task<CommandResult?> ToggleAsync(bool newValue)
    {
        if (!IsEnabled) return null;
        var version = _stateVersion;
        var previous = IsChecked;
        IsChecked = newValue;
        if (!string.IsNullOrWhiteSpace(Command) && Executor != null)
        {
            _isSubmitting = true;
            OnPropertyChanged(nameof(IsEnabled));
            var payload = new Dictionary<string, object?>
            {
                [Field ?? "value"] = newValue
            };
            try
            {
                var result = await Executor(PluginId, Command, payload);
                if ((result == null || !result.Success) && version == _stateVersion)
                {
                    IsChecked = previous; // Rollback
                }
                return result;
            }
            catch
            {
                if (version == _stateVersion) IsChecked = previous;
                throw;
            }
            finally
            {
                _isSubmitting = false;
                OnPropertyChanged(nameof(IsEnabled));
            }
        }
        return null;
    }
}

public class SelectElementModel : UiElementModel
{
    private string? _selectedValue;
    private string? _rawValBinding;
    private bool _isSubmitting;

    public override bool IsEnabled
    {
        get => base.IsEnabled && !_isSubmitting;
        set => base.IsEnabled = value;
    }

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
            var list = new List<SelectOption>();
            if (val is JsonElement elem && elem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in elem.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        var optVal = item.TryGetProperty("id", out var idProp) ? idProp.ToString()
                            : item.TryGetProperty("value", out var vProp) ? vProp.ToString() : null;
                        if (string.IsNullOrWhiteSpace(optVal)) continue;
                        var optLabel = item.TryGetProperty("name", out var nProp) ? nProp.ToString()
                            : item.TryGetProperty("label", out var lProp) ? lProp.ToString() : optVal;
                        list.Add(new SelectOption { Value = optVal, Label = optLabel });
                    }
                    else
                    {
                        var s = item.ToString();
                        list.Add(new SelectOption { Value = s, Label = s });
                    }
                }
            }
            if (list.Count != Options.Count || !list.Zip(Options).All(pair => pair.First.Value == pair.Second.Value && pair.First.Label == pair.Second.Label))
            {
                Options = list;
                OnPropertyChanged(nameof(Options));
            }
        }

        // 2. Selected value binding
        if (RawValueBinding != null && RawValueBinding.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawValueBinding, stateRoot);
            var selected = val?.ToString();
            if (SelectedValue != selected) SelectedValue = selected;
        }
    }

    public async Task<CommandResult?> SelectAsync(string value)
    {
        if (!IsEnabled) return null;
        if (string.IsNullOrWhiteSpace(Command) || Executor == null)
        {
            SelectedValue = value;
            return null;
        }

        _isSubmitting = true;
        OnPropertyChanged(nameof(IsEnabled));
        try
        {
            var result = await Executor(PluginId, Command, new Dictionary<string, object?> { [Field ?? "value"] = value });
            if (result.Success && RawValueBinding?.StartsWith("$state", StringComparison.Ordinal) != true)
                SelectedValue = value;
            return result;
        }
        finally
        {
            _isSubmitting = false;
            OnPropertyChanged(nameof(IsEnabled));
        }
    }
}

public class SliderElementModel : UiElementModel
{
    private double _currentValue;
    private double _authoritativeValue;
    private bool _isDragging;
    private string? _unit;
    private Task<CommandResult?>? _commandTask;
    private double? _pendingTargetValue;
    private double? _lastSentTarget;
    private long _lastSentAt;
    private int _authorityVersion;
    private int _lastSentAuthorityVersion;
    private bool _lastSendFailed;
    private static readonly TimeSpan CommandInterval = TimeSpan.FromMilliseconds(100);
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
            var number = val is double d ? d : double.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
            if (double.IsFinite(number))
            {
                AuthoritativeValue = number;
                _authorityVersion++;
                if (!IsDragging && _commandTask == null)
                    CurrentValue = number;
            }
        }
    }

    public void OnDragStart()
    {
        if (!IsEnabled) return;
        _lastSentTarget = null;
        IsDragging = true;
    }

    public void OnDragDelta(double newValue) => _ = SubmitValueAsync(newValue);

    public Task<CommandResult?> OnDragEndAsync(double? finalValue = null)
    {
        var target = finalValue ?? CurrentValue;
        var wasDragging = IsDragging;
        IsDragging = false;
        if (wasDragging && _lastSentTarget == target)
        {
            _pendingTargetValue = null;
            if (_commandTask != null) return _commandTask;
            if (_lastSendFailed || _lastSentAuthorityVersion != _authorityVersion) CurrentValue = AuthoritativeValue;
            return Task.FromResult<CommandResult?>(null);
        }
        return SubmitValueAsync(target);
    }

    public Task<CommandResult?> SubmitValueAsync(double targetValue)
    {
        if (!IsEnabled) return Task.FromResult<CommandResult?>(null);
        CurrentValue = targetValue;
        if (string.IsNullOrWhiteSpace(Command) || Executor == null)
            return Task.FromResult<CommandResult?>(null);
        _pendingTargetValue = targetValue;
        if (_commandTask != null) return _commandTask;
        var completion = new TaskCompletionSource<CommandResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _commandTask = completion.Task;
        _ = DrainPendingValuesAsync(completion);
        return completion.Task;
    }

    private async Task DrainPendingValuesAsync(TaskCompletionSource<CommandResult?> completion)
    {
        CommandResult? lastResult = null;
        try
        {
            while (_pendingTargetValue.HasValue)
            {
                var remaining = CommandInterval - Stopwatch.GetElapsedTime(_lastSentAt);
                if (_lastSentAt != 0 && remaining > TimeSpan.Zero)
                    await Task.Delay(remaining);
                if (_pendingTargetValue is not { } target || !IsEnabled) break;
                _pendingTargetValue = null;
                _lastSentTarget = target;
                _lastSentAt = Stopwatch.GetTimestamp();
                _lastSentAuthorityVersion = _authorityVersion;
                lastResult = await SendValueCommandAsync(target);
                _lastSendFailed = lastResult is { Success: false };
                if (_lastSendFailed && _pendingTargetValue == target) _pendingTargetValue = null;
            }
            if (!IsDragging && (_lastSendFailed || _lastSentAuthorityVersion != _authorityVersion))
                CurrentValue = AuthoritativeValue;
        }
        finally
        {
            _pendingTargetValue = null;
            _commandTask = null;
            completion.SetResult(lastResult);
        }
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
        catch (Exception ex)
        {
            return CommandResult.Fail(ex.Message, "COMMAND_ERROR");
        }
    }
}
