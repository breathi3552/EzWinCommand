using System.Text.Json;
using Microsoft.UI.Xaml;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Desktop.Renderer;

public class DeclarativeUiEngine
{
    public UiElementModel BuildElement(
        UiNode node,
        string pluginId,
        JsonElement initialState,
        CommandExecuteHandler executor,
        string hostBaseUrl = "")
    {
        var model = ConvertNode(node, pluginId, executor, hostBaseUrl);
        model.RefreshFromState(initialState, hostBaseUrl);
        return model;
    }

    public void RefreshElement(UiElementModel model, JsonElement stateRoot, string hostBaseUrl = "")
        => model.RefreshFromState(stateRoot, hostBaseUrl);

    public static void Refresh(UiElementModel model, JsonElement stateRoot, string hostBaseUrl = "")
        => model.RefreshFromState(stateRoot, hostBaseUrl);

    public static UIElement CreateWinUiElement(UiElementModel model)
        => DesktopUiControlFactory.CreateWinUiElement(model);

    public static UIElement CreateControl(UiElementModel model)
        => DesktopUiControlFactory.CreateControl(model);

    [Obsolete("Use CreateWinUiElement instead.")]
    public static UIElement CreateWpfElement(UiElementModel model)
        => DesktopUiControlFactory.CreateWinUiElement(model);

    public static DesktopUiControlDescriptor DescribeControl(UiElementModel model)
        => DesktopUiControlFactory.Describe(model);

    private UiElementModel ConvertNode(
        UiNode node,
        string pluginId,
        CommandExecuteHandler executor,
        string hostBaseUrl = "")
    {
        switch (node)
        {
            case SectionNode section:
            {
                var m = new SectionElementModel
                {
                    Id = section.Id, PluginId = pluginId,
                    Title = section.Title, Collapsible = section.Collapsible, IsCollapsed = section.Collapsed
                };
                PopulateChildren(m, section.Children, pluginId, executor, hostBaseUrl);
                return m;
            }
            case RowNode row:
            {
                var m = new RowElementModel
                {
                    Id = row.Id, PluginId = pluginId,
                    Justify = row.Justify, Align = row.Align, Gap = row.Gap
                };
                PopulateChildren(m, row.Children, pluginId, executor, hostBaseUrl);
                return m;
            }
            case ColumnNode col:
            {
                var m = new ColumnElementModel
                {
                    Id = col.Id, PluginId = pluginId,
                    Justify = col.Justify, Align = col.Align, Gap = col.Gap
                };
                PopulateChildren(m, col.Children, pluginId, executor, hostBaseUrl);
                return m;
            }
            case TextNode text:
                return new TextElementModel { Id = text.Id, PluginId = pluginId, RawTemplate = text.Value, Variant = text.Variant };
            case ImageNode img:
                return new ImageElementModel { Id = img.Id, PluginId = pluginId, RawSource = img.Source, Icon = img.Icon, Size = img.Size, Rounded = img.Rounded, BaseUrl = hostBaseUrl };
            case ProgressNode prog:
                return new ProgressElementModel { Id = prog.Id, PluginId = pluginId, RawValue = prog.Value, Max = prog.Max, RawMax = prog.Max, RawLabel = prog.Label, Label = prog.Label };
            case ButtonNode btn:
                return new ButtonElementModel
                {
                    Id = btn.Id, PluginId = pluginId, Label = btn.Label, Icon = btn.Icon, RawIconBinding = btn.Icon, Variant = btn.Variant,
                    ConfirmText = btn.ConfirmText, Command = btn.Command, ExplicitArgs = btn.Args, Field = btn.Field, Executor = executor
                };
            case InputNode inp:
            {
                var m = new InputElementModel
                {
                    Id = inp.Id,
                    PluginId = pluginId,
                    Field = inp.Field,
                    Label = inp.Label,
                    InputType = inp.InputType,
                    Placeholder = inp.Placeholder,
                    DefaultValue = inp.DefaultValue?.ToString(),
                    Command = inp.Command,
                    Executor = executor
                };
                if (!string.IsNullOrEmpty(m.DefaultValue) && !m.DefaultValue.StartsWith("$state"))
                {
                    m.SetInitialText(m.DefaultValue);
                }
                return m;
            }
            case SwitchNode sw:
            {
                var m = new SwitchElementModel { Id = sw.Id, PluginId = pluginId, Field = sw.Field, Label = sw.Label, Command = sw.Command, Executor = executor };
                if (sw.Value is string s) m.RawValueBinding = s;
                else if (sw.Value is bool b) m.IsChecked = b;
                return m;
            }
            case SelectNode sel:
            {
                var m = new SelectElementModel
                {
                    Id = sel.Id, PluginId = pluginId, Field = sel.Field, Label = sel.Label, Command = sel.Command,
                    OptionsBinding = sel.OptionsBinding, Options = sel.Options != null ? new List<SelectOption>(sel.Options) : new(), Executor = executor
                };
                if (sel.Value is string s) m.RawValueBinding = s;
                return m;
            }
            case SliderNode sl:
            {
                var m = new SliderElementModel
                {
                    Id = sl.Id, PluginId = pluginId, Field = sl.Field, Label = sl.Label, Command = sl.Command,
                    Min = sl.Min, Max = sl.Max, Step = sl.Step, Unit = sl.Unit, Executor = executor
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
                return new TextElementModel { PluginId = pluginId, RawTemplate = $"[Unsupported component '{node?.GetType().Name}']" };
        }
    }

    private void PopulateChildren(
        UiContainerElementModel container,
        IEnumerable<UiNode> children,
        string pluginId,
        CommandExecuteHandler executor,
        string hostBaseUrl)
    {
        foreach (var childNode in children)
        {
            var childModel = ConvertNode(childNode, pluginId, executor, hostBaseUrl);
            childModel.ParentContainer = container;
            container.Children.Add(childModel);
        }
    }
}
