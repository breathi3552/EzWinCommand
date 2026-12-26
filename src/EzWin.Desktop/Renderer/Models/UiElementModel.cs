#nullable enable
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EzWin.PluginAbstractions;
using EzWin.Protocol;

namespace EzWin.Desktop.Renderer;

public delegate Task<CommandResult> CommandExecuteHandler(string pluginId, string commandId, object? args);

public abstract class UiElementModel : INotifyPropertyChanged
{
    private bool _isVisible = true;
    private bool _isEnabled = true;
    private bool _isDisabled;
    private string? _visibleWhenExpression;
    private string? _enabledWhenExpression;

    public string? Id { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public UiContainerElementModel? ParentContainer { get; internal set; }

    public string? VisibleWhenExpression
    {
        get => _visibleWhenExpression;
        set
        {
            _visibleWhenExpression = value;
            OnPropertyChanged();
        }
    }

    public string? EnabledWhenExpression
    {
        get => _enabledWhenExpression;
        set
        {
            _enabledWhenExpression = value;
            OnPropertyChanged();
        }
    }

    public bool IsDisabled
    {
        get => _isDisabled;
        set
        {
            _isDisabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEffectivelyEnabled));
            OnPropertyChanged(nameof(IsEnabled));
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible != value)
            {
                _isVisible = value;
                OnPropertyChanged();
            }
        }
    }

    public virtual bool IsEnabled
    {
        get => _isEnabled && !_isDisabled;
        set
        {
            if (_isEnabled != value)
            {
                _isEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEffectivelyEnabled));
            }
        }
    }

    public bool IsEffectivelyEnabled => IsEnabled;

    public virtual void RefreshConditions(JsonElement stateRoot)
    {
        if (!string.IsNullOrWhiteSpace(VisibleWhenExpression))
        {
            IsVisible = StatePathResolver.EvaluateCondition(stateRoot, VisibleWhenExpression, defaultValue: true);
        }

        if (!string.IsNullOrWhiteSpace(EnabledWhenExpression))
        {
            IsEnabled = StatePathResolver.EvaluateCondition(stateRoot, EnabledWhenExpression, defaultValue: true);
        }
    }

    public abstract void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "");

    public virtual void UpdateState(JsonElement state, string hostBaseUrl = "")
    {
        RefreshFromState(state, hostBaseUrl);
    }
    public T? FindDescendant<T>(Func<T, bool>? predicate = null) where T : UiElementModel
    {
        if (this is T match && (predicate == null || predicate(match)))
        {
            return match;
        }
        if (this is UiContainerElementModel container)
        {
            foreach (var child in container.Children)
            {
                var nested = child.FindDescendant(predicate);
                if (nested != null) return nested;
            }
        }
        return null;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public abstract class UiContainerElementModel : UiElementModel
{
    public List<UiElementModel> Children { get; } = new();
    public void AddChild(UiElementModel child)
    {
        child.ParentContainer = this;
        Children.Add(child);
    }

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        foreach (var child in Children)
        {
            child.RefreshFromState(stateRoot, hostBaseUrl);
        }
    }

    public override void UpdateState(JsonElement state, string hostBaseUrl = "")
    {
        RefreshFromState(state, hostBaseUrl);
    }


    public bool CollectFields(Dictionary<string, object?> target)
    {
        foreach (var child in Children)
        {
            switch (child)
            {
                case InputElementModel input when !string.IsNullOrWhiteSpace(input.Field) && string.IsNullOrWhiteSpace(input.Command):
                    if (!input.TryGetArgument(out var value)) return false;
                    target[input.Field] = value;
                    break;
                case SelectElementModel select when !string.IsNullOrWhiteSpace(select.Field) && string.IsNullOrWhiteSpace(select.Command):
                    target[select.Field] = select.SelectedValue;
                    break;
                case SwitchElementModel sw when !string.IsNullOrWhiteSpace(sw.Field) && string.IsNullOrWhiteSpace(sw.Command):
                    target[sw.Field] = sw.IsChecked;
                    break;
                case SliderElementModel sl when !string.IsNullOrWhiteSpace(sl.Field) && string.IsNullOrWhiteSpace(sl.Command):
                    target[sl.Field] = sl.IsIntegerStep ? (object)(int)Math.Round(sl.CurrentValue) : sl.CurrentValue;
                    break;
                case UiContainerElementModel container:
                    if (!container.CollectFields(target)) return false;
                    break;
            }
        }
        return true;
    }
}
