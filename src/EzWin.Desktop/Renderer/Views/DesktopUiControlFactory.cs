using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace EzWin.Desktop.Renderer;

public static class DesktopUiControlFactory
{
    /// <summary>
    /// 获取声明式 UI 模型到 WinUI 3 控件的强类型描述符（可在无 UI 线程/无 XAML 上下文的测试中验证）。
    /// </summary>
    public static DesktopUiControlDescriptor Describe(UiElementModel model)
    {
        return model switch
        {
            SectionElementModel sec => new DesktopUiControlDescriptor(
                sec.Collapsible ? typeof(Expander) : typeof(Border),
                sec.Collapsible ? nameof(Expander) : nameof(Border),
                "Layout",
                sec),
            RowElementModel row => new DesktopUiControlDescriptor(typeof(StackPanel), nameof(StackPanel), "Layout", row),
            ColumnElementModel col => new DesktopUiControlDescriptor(typeof(StackPanel), nameof(StackPanel), "Layout", col),
            TextElementModel txt => new DesktopUiControlDescriptor(typeof(TextBlock), nameof(TextBlock), "Display", txt),
            ImageElementModel img => new DesktopUiControlDescriptor(typeof(Image), nameof(Image), "Display", img),
            ProgressElementModel prog => new DesktopUiControlDescriptor(typeof(ProgressBar), nameof(ProgressBar), "Display", prog),
            ButtonElementModel btn => new DesktopUiControlDescriptor(typeof(Button), nameof(Button), "Action", btn),
            InputElementModel inp => new DesktopUiControlDescriptor(typeof(TextBox), nameof(TextBox), "Input", inp),
            SwitchElementModel sw => new DesktopUiControlDescriptor(typeof(ToggleSwitch), nameof(ToggleSwitch), "Input", sw),
            SelectElementModel sel => new DesktopUiControlDescriptor(typeof(ComboBox), nameof(ComboBox), "Input", sel),
            SliderElementModel sl => new DesktopUiControlDescriptor(typeof(Slider), nameof(Slider), "Input", sl),
            _ => new DesktopUiControlDescriptor(typeof(TextBlock), nameof(TextBlock), "Unknown", model)
        };
    }

    /// <summary>
    /// 构造真实的 WinUI 3 UIElement 控件树（需在 WinUI 3 线程及 XAML 运行时上下文中调用）。
    /// </summary>
    public static UIElement CreateWinUiElement(UiElementModel model)
    {
        return model switch
        {
            SectionElementModel sec => CreateWinUiSection(sec),
            RowElementModel row => CreateWinUiRow(row),
            ColumnElementModel col => CreateWinUiColumn(col),
            TextElementModel txt => CreateWinUiText(txt),
            ImageElementModel img => CreateWinUiImage(img),
            ProgressElementModel prog => CreateWinUiProgress(prog),
            ButtonElementModel btn => CreateWinUiButton(btn),
            InputElementModel inp => CreateWinUiInput(inp),
            SwitchElementModel sw => CreateWinUiSwitch(sw),
            SelectElementModel sel => CreateWinUiSelect(sel),
            SliderElementModel sl => CreateWinUiSlider(sl),
            _ => new TextBlock { Text = "[Unknown UI Element]" }
        };
    }

    public static UIElement CreateControl(UiElementModel model) => CreateWinUiElement(model);

    [Obsolete("Use CreateWinUiElement instead.")]
    public static UIElement CreateWpfElement(UiElementModel model) => CreateWinUiElement(model);

    private static UIElement CreateWinUiSection(SectionElementModel model)
    {
        var container = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        foreach (var child in model.Children)
        {
            container.Children.Add(CreateWinUiElement(child));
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
            expander.Expanding += (_, _) => model.IsCollapsed = false;
            expander.Collapsed += (_, _) => model.IsCollapsed = true;
            return expander;
        }

        var border = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 0, 8)
        };

        var groupStack = new StackPanel();
        if (!string.IsNullOrWhiteSpace(model.Title))
        {
            groupStack.Children.Add(new TextBlock
            {
                Text = model.Title,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }
        groupStack.Children.Add(container);
        border.Child = groupStack;
        return border;
    }

    private static UIElement CreateWinUiRow(RowElementModel model)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 4)
        };
        foreach (var child in model.Children)
        {
            var element = CreateWinUiElement(child);
            if (element is FrameworkElement fe)
            {
                fe.Margin = new Thickness(4, 0, 4, 0);
            }
            panel.Children.Add(element);
        }
        return panel;
    }

    private static UIElement CreateWinUiColumn(ColumnElementModel model)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(0, 4, 0, 4)
        };
        foreach (var child in model.Children)
        {
            var element = CreateWinUiElement(child);
            if (element is FrameworkElement fe)
            {
                fe.Margin = new Thickness(0, 4, 0, 4);
            }
            panel.Children.Add(element);
        }
        return panel;
    }

    private static UIElement CreateWinUiText(TextElementModel model)
    {
        var tb = new TextBlock
        {
            Text = model.ResolvedText,
            Margin = new Thickness(0, 2, 0, 2)
        };
        if (model.Variant == "title")
        {
            tb.FontSize = 18;
            tb.FontWeight = FontWeights.Bold;
        }
        else if (model.Variant == "subtitle")
        {
            tb.FontSize = 14;
            tb.FontWeight = FontWeights.Medium;
        }
        else if (model.Variant == "caption")
        {
            tb.FontSize = 10;
        }

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedText))
            {
                tb.DispatcherQueue?.TryEnqueue(() => tb.Text = model.ResolvedText);
            }
        };
        return tb;
    }

    private static UIElement CreateWinUiImage(ImageElementModel model)
    {
        var image = new Image
        {
            Width = 64,
            Height = 64,
            Margin = new Thickness(4)
        };

        if (Uri.TryCreate(model.ResolvedSource, UriKind.Absolute, out var uri))
        {
            image.Source = new BitmapImage(uri);
        }

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedSource))
            {
                image.DispatcherQueue?.TryEnqueue(() =>
                {
                    if (Uri.TryCreate(model.ResolvedSource, UriKind.Absolute, out var updatedUri))
                    {
                        image.Source = new BitmapImage(updatedUri);
                    }
                });
            }
        };
        return image;
    }

    private static UIElement CreateWinUiProgress(ProgressElementModel model)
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
                pb.DispatcherQueue?.TryEnqueue(() => pb.Value = model.ResolvedValue);
            }
        };
        return pb;
    }

    private static UIElement CreateWinUiButton(ButtonElementModel model)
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
            btn.DispatcherQueue?.TryEnqueue(() =>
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

    private static UIElement CreateWinUiInput(InputElementModel model)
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

    private static UIElement CreateWinUiSwitch(SwitchElementModel model)
    {
        var toggle = new ToggleSwitch
        {
            Header = model.Label,
            IsOn = model.IsChecked,
            Margin = new Thickness(4)
        };
        toggle.Toggled += async (_, _) => await model.ToggleAsync(toggle.IsOn);

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.IsChecked))
            {
                toggle.DispatcherQueue?.TryEnqueue(() => toggle.IsOn = model.IsChecked);
            }
        };
        return toggle;
    }

    private static UIElement CreateWinUiSelect(SelectElementModel model)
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
            combo.DispatcherQueue?.TryEnqueue(() =>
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

    private static UIElement CreateWinUiSlider(SliderElementModel model)
    {
        var slider = new Slider
        {
            Minimum = model.Min,
            Maximum = model.Max,
            StepFrequency = model.Step,
            Value = model.CurrentValue,
            Margin = new Thickness(4),
            MinWidth = 160
        };

        slider.ValueChanged += (_, e) =>
        {
            model.OnDragDelta(e.NewValue);
        };

        slider.PointerPressed += (_, _) => model.OnDragStart();
        slider.PointerReleased += async (_, _) => await model.OnDragEndAsync(slider.Value);
        slider.PointerCaptureLost += async (_, _) => await model.OnDragEndAsync(slider.Value);

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.CurrentValue) && !model.IsDragging)
            {
                slider.DispatcherQueue?.TryEnqueue(() => slider.Value = model.CurrentValue);
            }
        };
        return slider;
    }
}
