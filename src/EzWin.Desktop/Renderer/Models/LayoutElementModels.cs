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
