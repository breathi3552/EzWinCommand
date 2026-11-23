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
    public string? Id { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public UiContainerElementModel? ParentContainer { get; internal set; }

    public abstract void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "");

    public abstract DesktopUiControlDescriptor DescribeControl();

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
        foreach (var child in Children)
        {
            child.RefreshFromState(stateRoot, hostBaseUrl);
        }
    }

    public override void UpdateState(JsonElement state, string hostBaseUrl = "")
    {
        foreach (var child in Children)
        {
            child.UpdateState(state, hostBaseUrl);
        }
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
