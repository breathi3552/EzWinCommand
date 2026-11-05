using Microsoft.UI.Xaml.Controls;

namespace EzWin.Desktop.Renderer;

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

    public override DesktopUiControlDescriptor DescribeControl()
    {
        return new DesktopUiControlDescriptor(
            Collapsible ? typeof(Expander) : typeof(Border),
            Collapsible ? nameof(Expander) : nameof(Border),
            "Layout",
            this);
    }
}

public class RowElementModel : UiContainerElementModel
{
    public string? Justify { get; set; }
    public string? Align { get; set; }
    public string? Gap { get; set; }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(StackPanel), nameof(StackPanel), "Layout", this);
}

public class ColumnElementModel : UiContainerElementModel
{
    public string? Justify { get; set; }
    public string? Align { get; set; }
    public string? Gap { get; set; }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(StackPanel), nameof(StackPanel), "Layout", this);
}
