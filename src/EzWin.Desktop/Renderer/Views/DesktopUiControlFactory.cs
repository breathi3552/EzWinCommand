using Windows.UI;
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
        return model != null
            ? model.DescribeControl()
            : new DesktopUiControlDescriptor(typeof(TextBlock), nameof(TextBlock), "Unknown", null!);
    }

    /// <summary>
    /// 构造真实的 WinUI 3 UIElement 控件树（需在 WinUI 3 线程及 XAML 运行时上下文中调用）。
    /// </summary>
    public static UIElement CreateWinUiElement(UiElementModel model)
    {
        var element = model switch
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

        if (element is FrameworkElement fe)
        {
            fe.Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        if (element is Control ctrl)
        {
            ctrl.IsEnabled = model.IsEnabled;
        }

        model.PropertyChanged += (_, e) =>
        {
            void SyncState()
            {
                if (e.PropertyName == nameof(model.IsVisible) && element is FrameworkElement targetFe)
                {
                    targetFe.Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed;
                }
                if (e.PropertyName is nameof(model.IsEnabled) or nameof(model.IsEffectivelyEnabled) && element is Control targetCtrl)
                {
                    targetCtrl.IsEnabled = model.IsEnabled;
                }
            }

            if (element.DispatcherQueue != null)
            {
                element.DispatcherQueue.TryEnqueue(SyncState);
            }
            else
            {
                SyncState();
            }
        };

        return element;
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
            var collapsibleBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.LightGray),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 4, 0, 8),
                Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 248, 250, 252)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var collapsibleStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
            string FormatHeaderText(bool collapsed) =>
                $"{(collapsed ? "▶" : "▼")}  {model.Title ?? "Section"}";

            var toggleBtn = new Button
            {
                Content = FormatHeaderText(model.IsCollapsed),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(4, 4, 4, 4)
            };

            container.Visibility = model.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;

            toggleBtn.Click += (_, _) =>
            {
                model.ToggleCollapse();
                toggleBtn.Content = FormatHeaderText(model.IsCollapsed);
                container.Visibility = model.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;
            };

            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(model.IsCollapsed) or nameof(model.Title))
                {
                    toggleBtn.DispatcherQueue?.TryEnqueue(() =>
                    {
                        toggleBtn.Content = FormatHeaderText(model.IsCollapsed);
                        container.Visibility = model.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;
                    });
                }
            };

            collapsibleStack.Children.Add(toggleBtn);
            collapsibleStack.Children.Add(container);
            collapsibleBorder.Child = collapsibleStack;
            return collapsibleBorder;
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
        double dimension = model.Size?.ToLowerInvariant() switch
        {
            "sm" => 40,
            "lg" => 96,
            _ => 64
        };

        var border = new Border
        {
            Width = dimension,
            Height = dimension,
            CornerRadius = new CornerRadius(model.Rounded ? dimension / 2 : 8),
            Background = new SolidColorBrush(Color.FromArgb(255, 0xF1, 0xF5, 0xF9)),
            Margin = new Thickness(4)
        };

        var grid = new Grid();

        var placeholder = new TextBlock
        {
            Text = model.PlaceholderSymbol,
            FontSize = 24,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = model.HasValidImageUri ? Visibility.Collapsed : Visibility.Visible
        };

        var image = new Image
        {
            Width = dimension,
            Height = dimension,
            Stretch = Stretch.UniformToFill,
            Visibility = model.HasValidImageUri ? Visibility.Visible : Visibility.Collapsed
        };

        if (model.HasValidImageUri && Uri.TryCreate(model.ResolvedSource, UriKind.Absolute, out var uri))
        {
            image.Source = new BitmapImage(uri);
        }

        grid.Children.Add(placeholder);
        grid.Children.Add(image);
        border.Child = grid;

        void UpdateVisual()
        {
            placeholder.Text = model.PlaceholderSymbol;
            if (model.HasValidImageUri && Uri.TryCreate(model.ResolvedSource, UriKind.Absolute, out var updatedUri))
            {
                image.Source = new BitmapImage(updatedUri);
                image.Visibility = Visibility.Visible;
                placeholder.Visibility = Visibility.Collapsed;
            }
            else
            {
                image.Source = null;
                image.Visibility = Visibility.Collapsed;
                placeholder.Visibility = Visibility.Visible;
            }
        }

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedSource) ||
                e.PropertyName == nameof(model.HasValidImageUri) ||
                e.PropertyName == nameof(model.PlaceholderSymbol) ||
                e.PropertyName == nameof(model.Icon))
            {
                border.DispatcherQueue?.TryEnqueue(UpdateVisual);
            }
        };

        return border;
    }

    private static UIElement CreateWinUiProgress(ProgressElementModel model)
    {
        var root = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(0, 4, 0, 4)
        };

        var headerGrid = new Grid
        {
            Margin = new Thickness(0, 0, 0, 4)
        };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelTb = new TextBlock
        {
            Text = model.Label ?? string.Empty,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(labelTb, 0);

        var valueTb = new TextBlock
        {
            Text = model.FormattedProgressText,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(valueTb, 1);

        headerGrid.Children.Add(labelTb);
        headerGrid.Children.Add(valueTb);
        root.Children.Add(headerGrid);

        var pb = new ProgressBar
        {
            Maximum = model.Max,
            Value = model.ResolvedValue,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 2)
        };

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ResolvedValue))
            {
                pb.DispatcherQueue?.TryEnqueue(() => pb.Value = model.ResolvedValue);
            }
            if (e.PropertyName == nameof(model.Max))
            {
                pb.DispatcherQueue?.TryEnqueue(() => pb.Maximum = model.Max);
            }
            if (e.PropertyName == nameof(model.FormattedProgressText) ||
                e.PropertyName == nameof(model.ResolvedValue) ||
                e.PropertyName == nameof(model.Max))
            {
                valueTb.DispatcherQueue?.TryEnqueue(() => valueTb.Text = model.FormattedProgressText);
            }
            if (e.PropertyName == nameof(model.Label) || e.PropertyName == nameof(model.ResolvedLabel))
            {
                labelTb.DispatcherQueue?.TryEnqueue(() => labelTb.Text = model.Label ?? string.Empty);
            }
        };

        root.Children.Add(pb);
        return root;
    }

    private static UIElement CreateWinUiButton(ButtonElementModel model)
    {
        var btn = new Button
        {
            Content = model.DisplayContent,
            IsEnabled = model.IsEnabled && !model.IsLoading,
            Margin = new Thickness(4),
            Padding = new Thickness(8, 4, 8, 4)
        };
        btn.Click += async (_, _) => await model.ExecuteAsync();

        model.PropertyChanged += (_, e) =>
        {
            btn.DispatcherQueue?.TryEnqueue(() =>
            {
                btn.Content = model.DisplayContent;
                btn.IsEnabled = model.IsEnabled && !model.IsLoading;
            });
        };
        return btn;
    }

    private static UIElement CreateWinUiInput(InputElementModel model)
    {
        var isUpdatingFromModel = false;
        if (string.Equals(model.InputType, "password", StringComparison.OrdinalIgnoreCase))
        {
            var pb = new PasswordBox
            {
                Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label,
                Password = model.CurrentText,
                PlaceholderText = model.Placeholder ?? string.Empty,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(4),
                MinWidth = 120
            };
            pb.PasswordChanged += (_, _) =>
            {
                if (isUpdatingFromModel) return;
                model.CurrentText = pb.Password;
            };
            if (!string.IsNullOrWhiteSpace(model.Command))
            {
                pb.KeyDown += (_, e) =>
                {
                    if (e.Key == global::Windows.System.VirtualKey.Enter)
                    {
                        _ = model.SubmitAsync();
                    }
                };
            }
            model.PropertyChanged += (_, e) =>
            {
                void UpdatePassword()
                {
                    if (e.PropertyName == nameof(model.Label))
                    {
                        pb.Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label;
                    }
                    if (e.PropertyName is nameof(model.CurrentText) or nameof(model.Value))
                    {
                        if (pb.Password != model.CurrentText)
                        {
                            isUpdatingFromModel = true;
                            try
                            {
                                pb.Password = model.CurrentText ?? string.Empty;
                            }
                            finally
                            {
                                isUpdatingFromModel = false;
                            }
                        }
                    }
                }

                if (pb.DispatcherQueue != null)
                {
                    pb.DispatcherQueue.TryEnqueue(UpdatePassword);
                }
                else
                {
                    UpdatePassword();
                }
            };
            return pb;
        }

        var tb = new TextBox
        {
            Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label,
            Text = model.CurrentText,
            PlaceholderText = model.Placeholder ?? string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(4),
            MinWidth = 120
        };
        tb.TextChanged += (_, _) =>
        {
            if (isUpdatingFromModel) return;
            model.CurrentText = tb.Text;
        };
        if (!string.IsNullOrWhiteSpace(model.Command))
        {
            tb.KeyDown += (_, e) =>
            {
                if (e.Key == global::Windows.System.VirtualKey.Enter)
                {
                    _ = model.SubmitAsync();
                }
            };
        }
        model.PropertyChanged += (_, e) =>
        {
            void UpdateText()
            {
                if (e.PropertyName == nameof(model.Label))
                {
                    tb.Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label;
                }
                if (e.PropertyName is nameof(model.CurrentText) or nameof(model.Value))
                {
                    if (tb.Text != model.CurrentText)
                    {
                        isUpdatingFromModel = true;
                        try
                        {
                            tb.Text = model.CurrentText ?? string.Empty;
                        }
                        finally
                        {
                            isUpdatingFromModel = false;
                        }
                    }
                }
            }

            if (tb.DispatcherQueue != null)
            {
                tb.DispatcherQueue.TryEnqueue(UpdateText);
            }
            else
            {
                UpdateText();
            }
        };
        return tb;
    }

    private static UIElement CreateWinUiSwitch(SwitchElementModel model)
    {
        var isUpdatingFromModel = false;
        var toggle = new ToggleSwitch
        {
            Header = model.Label,
            IsOn = model.IsChecked,
            Margin = new Thickness(4)
        };
        toggle.Toggled += async (_, _) =>
        {
            if (isUpdatingFromModel) return;
            if (toggle.IsOn != model.IsChecked)
            {
                await model.ToggleAsync(toggle.IsOn);
            }
        };

        model.PropertyChanged += (_, e) =>
        {
            void UpdateSwitch()
            {
                if (e.PropertyName == nameof(model.IsChecked))
                {
                    if (toggle.IsOn != model.IsChecked)
                    {
                        isUpdatingFromModel = true;
                        try
                        {
                            toggle.IsOn = model.IsChecked;
                        }
                        finally
                        {
                            isUpdatingFromModel = false;
                        }
                    }
                }
                if (e.PropertyName == nameof(model.Label))
                {
                    toggle.Header = model.Label;
                }
            }

            if (toggle.DispatcherQueue != null)
            {
                toggle.DispatcherQueue.TryEnqueue(UpdateSwitch);
            }
            else
            {
                UpdateSwitch();
            }
        };
        return toggle;
    }

    private static UIElement CreateWinUiSelect(SelectElementModel model)
    {
        var isUpdatingFromModel = false;
        var combo = new ComboBox
        {
            Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = "Label",
            SelectedValuePath = "Value",
            ItemsSource = model.Options,
            SelectedValue = model.SelectedValue,
            Margin = new Thickness(4),
            MinWidth = 140
        };
        combo.SelectionChanged += async (_, _) =>
        {
            if (isUpdatingFromModel) return;
            if (combo.SelectedValue is string val && val != model.SelectedValue)
            {
                await model.SelectAsync(val);
            }
        };

        model.PropertyChanged += (_, e) =>
        {
            void UpdateSelect()
            {
                isUpdatingFromModel = true;
                try
                {
                    if (e.PropertyName == nameof(model.Label))
                    {
                        combo.Header = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label;
                    }
                    if (e.PropertyName == nameof(model.Options))
                    {
                        combo.ItemsSource = null;
                        combo.ItemsSource = model.Options;
                        combo.SelectedValue = model.SelectedValue;
                    }
                    if (e.PropertyName == nameof(model.SelectedValue))
                    {
                        if (combo.SelectedValue as string != model.SelectedValue)
                        {
                            combo.SelectedValue = model.SelectedValue;
                        }
                    }
                }
                finally
                {
                    isUpdatingFromModel = false;
                }
            }

            if (combo.DispatcherQueue != null)
            {
                combo.DispatcherQueue.TryEnqueue(UpdateSelect);
            }
            else
            {
                UpdateSelect();
            }
        };
        return combo;
    }

    private static UIElement CreateWinUiSlider(SliderElementModel model)
    {
        var isUpdatingFromModel = false;
        var root = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(4)
        };

        var headerGrid = new Grid
        {
            Margin = new Thickness(0, 0, 0, 4)
        };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelTb = new TextBlock
        {
            Text = model.Label ?? string.Empty,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(labelTb, 0);

        var valueTb = new TextBlock
        {
            Text = model.FormattedValueText,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(valueTb, 1);

        headerGrid.Children.Add(labelTb);
        headerGrid.Children.Add(valueTb);
        root.Children.Add(headerGrid);

        var slider = new Slider
        {
            Minimum = model.Min,
            Maximum = model.Max,
            StepFrequency = model.Step,
            Value = model.CurrentValue,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 2),
            MinWidth = 160
        };

        slider.ValueChanged += async (_, e) =>
        {
            if (isUpdatingFromModel) return;
            if (model.IsDragging)
            {
                model.OnDragDelta(e.NewValue);
            }
            else
            {
                await model.SubmitValueAsync(e.NewValue);
            }
        };

        slider.PointerPressed += (_, _) => model.OnDragStart();
        slider.PointerReleased += async (_, _) => await model.OnDragEndAsync(slider.Value);
        slider.PointerCaptureLost += async (_, _) => await model.OnDragEndAsync(slider.Value);

        model.PropertyChanged += (_, e) =>
        {
            void UpdateSlider()
            {
                if (e.PropertyName == nameof(model.CurrentValue) && !model.IsDragging)
                {
                    if (Math.Abs(slider.Value - model.CurrentValue) > 1e-4)
                    {
                        isUpdatingFromModel = true;
                        try
                        {
                            slider.Value = model.CurrentValue;
                        }
                        finally
                        {
                            isUpdatingFromModel = false;
                        }
                    }
                }
                if (e.PropertyName == nameof(model.FormattedValueText) || e.PropertyName == nameof(model.CurrentValue))
                {
                    valueTb.Text = model.FormattedValueText;
                }
                if (e.PropertyName == nameof(model.Label))
                {
                    labelTb.Text = model.Label ?? string.Empty;
                }
            }

            if (slider.DispatcherQueue != null)
            {
                slider.DispatcherQueue.TryEnqueue(UpdateSlider);
            }
            else
            {
                UpdateSlider();
            }
        };
        root.Children.Add(slider);
        return root;
    }
}
