using System.Windows;
using System.Windows.Controls;

namespace EzWin.Desktop.Renderer;

public static class DesktopUiControlFactory
{
    public static FrameworkElement CreateControl(UiElementModel model)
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

    public static FrameworkElement CreateWpfElement(UiElementModel model) => CreateControl(model);

    private static FrameworkElement CreateWpfSection(SectionElementModel model)
    {
        var container = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        foreach (var child in model.Children)
        {
            container.Children.Add(CreateControl(child));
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
            var element = CreateControl(child);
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
            var element = CreateControl(child);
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
}
