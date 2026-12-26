using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace EzWin.Desktop.Renderer;

public static class DesktopUiControlFactory
{
    public static UIElement CreateWinUiElement(UiElementModel model)
    {
        FrameworkElement element = model switch
        {
            SectionElementModel section => CreateSection(section),
            RowElementModel row => CreateRow(row),
            ColumnElementModel column => CreateColumn(column),
            TextElementModel text => CreateText(text),
            ImageElementModel image => CreateImage(image),
            ProgressElementModel progress => CreateProgress(progress),
            ButtonElementModel button => CreateButton(button),
            InputElementModel input => CreateInput(input),
            SwitchElementModel toggle => CreateSwitch(toggle),
            SelectElementModel select => CreateSelect(select),
            SliderElementModel slider => CreateSlider(slider),
            _ => throw new NotSupportedException($"不支持的控件：{model.GetType().Name}")
        };
        Bind(element, model, property =>
        {
            if (property is null or nameof(model.IsVisible))
                element.Visibility = model.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            if (element is Control control && property is null or nameof(model.IsEnabled) or nameof(model.IsEffectivelyEnabled))
                control.IsEnabled = model.IsEnabled;
        });
        return element;
    }

    public static UIElement CreateControl(UiElementModel model) => CreateWinUiElement(model);

    [Obsolete("Use CreateWinUiElement instead.")]
    public static UIElement CreateWpfElement(UiElementModel model) => CreateWinUiElement(model);

    // Models are updated on the window thread. An unloaded visual tree must not be retained by its model.
    private static void Bind(FrameworkElement element, UiElementModel model, Action<string?> update)
    {
        PropertyChangedEventHandler handler = (_, e) => update(e.PropertyName);
        update(null);
        element.Loaded += (_, _) =>
        {
            update(null);
            model.PropertyChanged += handler;
        };
        element.Unloaded += (_, _) => model.PropertyChanged -= handler;
    }

    private static FrameworkElement CreateSection(SectionElementModel model)
    {
        var body = new StackPanel { Spacing = 8 };
        foreach (var child in model.Children)
            body.Children.Add(CreateWinUiElement(child));
        if (model.Collapsible)
        {
            var expander = new Expander { Header = model.Title ?? "详细信息", Content = body, HorizontalAlignment = HorizontalAlignment.Stretch };
            expander.Expanding += (_, _) => model.IsCollapsed = false;
            expander.Collapsed += (_, _) => model.IsCollapsed = true;
            Bind(expander, model, property =>
            {
                if (property is null or nameof(model.IsCollapsed)) expander.IsExpanded = !model.IsCollapsed;
            });
            return expander;
        }
        if (string.IsNullOrWhiteSpace(model.Title)) return body;
        var group = new StackPanel { Spacing = 8 };
        group.Children.Add(new TextBlock { Text = model.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        group.Children.Add(body);
        return group;
    }

    private static FrameworkElement CreateRow(RowElementModel model)
    {
        var gap = Gap(model.Gap);
        var alignment = model.Align switch
        {
            "start" => VerticalAlignment.Top,
            "end" => VerticalAlignment.Bottom,
            "stretch" => VerticalAlignment.Stretch,
            _ => VerticalAlignment.Center
        };
        if (model.Children.Count > 1 && model.Justify is "space-between" or "space-around")
        {
            var grid = new Grid { ColumnSpacing = gap };
            bool around = model.Justify == "space-around";
            void Spacer(double weight) => grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            if (around) Spacer(0.5);
            foreach (var child in model.Children)
            {
                var element = (FrameworkElement)CreateWinUiElement(child);
                element.VerticalAlignment = alignment;
                Grid.SetColumn(element, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(element);
                Spacer(1);
            }
            grid.ColumnDefinitions.RemoveAt(grid.ColumnDefinitions.Count - 1);
            if (around) Spacer(0.5);
            return grid;
        }
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = gap,
            HorizontalAlignment = model.Justify switch
            {
                "center" or "space-around" => HorizontalAlignment.Center,
                "end" => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Left
            }
        };
        foreach (var child in model.Children)
        {
            var element = (FrameworkElement)CreateWinUiElement(child);
            element.VerticalAlignment = alignment;
            row.Children.Add(element);
        }
        return row;
    }

    private static StackPanel CreateColumn(ColumnElementModel model)
    {
        var column = new StackPanel { Spacing = Gap(model.Gap) };
        foreach (var child in model.Children)
        {
            var element = (FrameworkElement)CreateWinUiElement(child);
            element.HorizontalAlignment = model.Align switch
            {
                "start" => HorizontalAlignment.Left,
                "center" => HorizontalAlignment.Center,
                "end" => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Stretch
            };
            column.Children.Add(element);
        }
        return column;
    }

    private static double Gap(string? gap) => gap switch { "sm" => 4, "lg" => 12, _ => 8 };

    private static FrameworkElement CreateText(TextElementModel model)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        switch (model.Variant)
        {
            case "title": text.FontSize = 18; text.FontWeight = Microsoft.UI.Text.FontWeights.Bold; break;
            case "subtitle": text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; break;
            case "caption": text.FontSize = 12; ApplyBrush("TextFillColorSecondaryBrush", brush => text.Foreground = brush); break;
            case "badge": text.FontSize = 12; text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; break;
        }
        Bind(text, model, property =>
        {
            if (property is null or nameof(model.ResolvedText)) text.Text = model.ResolvedText;
        });
        if (model.Variant != "badge") return text;
        var badge = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 2), Child = text, HorizontalAlignment = HorizontalAlignment.Left };
        ApplyBrush("SubtleFillColorSecondaryBrush", brush => badge.Background = brush);
        return badge;
    }

    private static FrameworkElement CreateImage(ImageElementModel model)
    {
        var size = model.Size switch { "sm" => 40, "lg" => 96, _ => 64 };
        var placeholder = CreateIcon(model.Icon ?? "music", 24);
        var image = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        var grid = new Grid { Children = { placeholder, image } };
        var border = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(model.Rounded ? size / 2d : 8), Child = grid };
        ApplyBrush("SubtleFillColorSecondaryBrush", brush => border.Background = brush);
        string? currentSource = null;
        Bind(border, model, property =>
        {
            if (property is null or nameof(model.Icon)) placeholder.Glyph = IconGlyph(model.Icon ?? "music");
            if (property is not (null or nameof(model.ResolvedSource)) || model.ResolvedSource == currentSource) return;
            currentSource = model.ResolvedSource;
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            placeholder.Visibility = Visibility.Visible;
            if (!Uri.TryCreate(currentSource, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return;
            var bitmap = new BitmapImage();
            bitmap.ImageOpened += (_, _) =>
            {
                if (!ReferenceEquals(image.Source, bitmap)) return;
                image.Visibility = Visibility.Visible;
                placeholder.Visibility = Visibility.Collapsed;
            };
            image.Source = bitmap;
            bitmap.UriSource = uri;
        });
        border.Unloaded += (_, _) =>
        {
            currentSource = null;
            image.Source = null;
        };
        return border;
    }

    private static FrameworkElement CreateProgress(ProgressElementModel model)
    {
        var bar = new ProgressBar();
        var root = WithValueLabel(bar, out var label, out var value);
        Bind(root, model, property =>
        {
            if (property is null or nameof(model.Label)) label.Text = model.Label ?? string.Empty;
            if (property is null or nameof(model.FormattedProgressText))
            {
                bar.Maximum = Math.Max(1, model.Max);
                bar.Value = Math.Clamp(model.ResolvedValue, 0, bar.Maximum);
                value.Text = model.FormattedProgressText;
            }
        });
        return root;
    }

    private static FrameworkElement CreateButton(ButtonElementModel model)
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var icon = CreateIcon(null);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, label } };
        var button = new Button { Content = content };
        if (model.Variant == "primary" && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style) && style is Style accent)
            button.Style = accent;
        else if (model.Variant == "danger")
            ApplyBrush("SystemFillColorCriticalBrush", brush => button.Foreground = brush);
        bool confirming = false;
        void SyncButton()
        {
            var iconName = model.ResolvedIcon;
            icon.Glyph = IconGlyph(iconName);
            icon.Visibility = !model.IsLoading && !string.IsNullOrWhiteSpace(iconName) ? Visibility.Visible : Visibility.Collapsed;
            var text = model.IsLoading ? "执行中…" : model.Label ?? (icon.Visibility == Visibility.Visible ? string.Empty : model.Command ?? "执行");
            label.Text = text;
            label.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(button, model.Label ?? model.ResolvedIcon ?? model.Command ?? "执行");
            button.IsEnabled = model.IsEnabled && !confirming;
        }
        button.Click += async (_, _) =>
        {
            if (!model.IsEnabled || confirming) return;
            if (!string.IsNullOrWhiteSpace(model.ConfirmText))
            {
                if (button.XamlRoot == null) return;
                confirming = true;
                SyncButton();
                try
                {
                    var dialog = new ContentDialog
                    {
                        XamlRoot = button.XamlRoot, Title = model.Label ?? "确认操作", Content = model.ConfirmText,
                        PrimaryButtonText = "确认", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
                    };
                    if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                }
                finally
                {
                    confirming = false;
                    SyncButton();
                }
            }
            await model.ConfirmAndExecuteAsync();
        };
        Bind(button, model, property =>
        {
            if (property is null or nameof(model.DisplayContent) or nameof(model.IsEnabled)) SyncButton();
        });
        return button;
    }

    private static FrameworkElement CreateInput(InputElementModel model)
    {
        Control input;
        Action syncText;
        if (model.InputType == "password")
        {
            var password = new PasswordBox { Header = model.Label, PlaceholderText = model.Placeholder ?? string.Empty };
            password.PasswordChanged += (_, _) => model.CurrentText = password.Password;
            input = password;
            syncText = () => { if (password.Password != model.CurrentText) password.Password = model.CurrentText; };
        }
        else
        {
            var text = new TextBox { Header = model.Label, PlaceholderText = model.Placeholder ?? string.Empty };
            if (model.InputType == "number")
                text.InputScope = new InputScope { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } };
            text.TextChanged += (_, _) => model.CurrentText = text.Text;
            input = text;
            syncText = () => { if (text.Text != model.CurrentText) text.Text = model.CurrentText; };
        }
        input.MinWidth = 120;
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        ApplyBrush("SystemFillColorCriticalBrush", brush => error.Foreground = brush);
        var root = new StackPanel { Spacing = 4, Children = { input, error } };
        if (!string.IsNullOrWhiteSpace(model.Command))
        {
            input.KeyDown += async (_, args) =>
            {
                if (args.Key != global::Windows.System.VirtualKey.Enter) return;
                args.Handled = true;
                await model.SubmitAsync();
            };
        }
        Bind(root, model, property =>
        {
            if (property is null or nameof(model.CurrentText)) syncText();
            if (property is null or nameof(model.IsEnabled)) input.IsEnabled = model.IsEnabled;
            if (property is null or nameof(model.ValidationError))
            {
                error.Text = model.ValidationError ?? string.Empty;
                error.Visibility = model.ValidationError == null ? Visibility.Collapsed : Visibility.Visible;
            }
        });
        return root;
    }

    private static ToggleSwitch CreateSwitch(SwitchElementModel model)
    {
        var toggle = new ToggleSwitch { Header = model.Label };
        toggle.Toggled += async (_, _) =>
        {
            if (toggle.IsOn != model.IsChecked) await model.ToggleAsync(toggle.IsOn);
        };
        Bind(toggle, model, property =>
        {
            if (property is null or nameof(model.IsChecked)) toggle.IsOn = model.IsChecked;
        });
        return toggle;
    }

    private static ComboBox CreateSelect(SelectElementModel model)
    {
        var combo = new ComboBox
        {
            Header = model.Label, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 120,
            DisplayMemberPath = "Label", SelectedValuePath = "Value"
        };
        bool syncing = false;
        void SyncSelection(bool syncOptions)
        {
            syncing = true;
            try
            {
                if (syncOptions) combo.ItemsSource = model.Options;
                combo.SelectedValue = model.SelectedValue;
            }
            finally { syncing = false; }
        }
        combo.SelectionChanged += async (_, _) =>
        {
            if (syncing || combo.SelectedValue is not string value || value == model.SelectedValue) return;
            var request = model.SelectAsync(value);
            SyncSelection(false);
            await request;
        };
        Bind(combo, model, property =>
        {
            if (property is null or nameof(model.Options) or nameof(model.SelectedValue))
                SyncSelection(property is null or nameof(model.Options));
        });
        return combo;
    }

    private static FrameworkElement CreateSlider(SliderElementModel model)
    {
        var slider = new Slider
        {
            Minimum = model.Min, Maximum = model.Max, StepFrequency = model.Step,
            MinWidth = 140
        };
        AutomationProperties.SetName(slider, model.Label ?? model.Command ?? "滑块");
        var root = WithValueLabel(slider, out var label, out var value);
        label.Text = model.Label ?? string.Empty;
        bool syncing = false;
        slider.ValueChanged += async (_, args) =>
        {
            if (syncing) return;
            if (model.IsDragging) model.OnDragDelta(args.NewValue);
            else await model.SubmitValueAsync(args.NewValue);
        };
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => model.OnDragStart()), true);
        async void EndDrag(object sender, PointerRoutedEventArgs args)
        {
            if (model.IsDragging) await model.OnDragEndAsync(slider.Value);
        }
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(EndDrag), true);
        slider.PointerCaptureLost += EndDrag;
        Bind(root, model, property =>
        {
            if (property is null or nameof(model.IsEnabled)) slider.IsEnabled = model.IsEnabled;
            if (property is null or nameof(model.CurrentValue))
            {
                syncing = true;
                try { if (!model.IsDragging) slider.Value = model.CurrentValue; }
                finally { syncing = false; }
            }
            if (property is null or nameof(model.FormattedValueText)) value.Text = model.FormattedValueText;
        });
        return root;
    }

    private static StackPanel WithValueLabel(FrameworkElement control, out TextBlock label, out TextBlock value)
    {
        label = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.Medium };
        value = new TextBlock { TextAlignment = TextAlignment.Right };
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } },
            Children = { label, value }
        };
        Grid.SetColumn(value, 1);
        return new StackPanel { Spacing = 4, Children = { header, control } };
    }

    private static FontIcon CreateIcon(string? icon, double size = 16) => new()
    {
        Glyph = IconGlyph(icon), FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons"),
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static string IconGlyph(string? name) => name?.ToLowerInvariant() switch
    {
        "play" => "\uE768", "pause" => "\uE769", "skip-prev" or "previous" => "\uE892",
        "skip-next" or "next" => "\uE893", "shield-moon" or "display" or "moon" => "\uE708",
        "rocket" or "launch" => "\uE768", "esports" or "gamepad" => "\uE7FC", "volume" or "audio" or "speaker" => "\uE767",
        "music" or "media" => "\uEC4F", "image" or "photo" => "\uEB9F", null or "" => string.Empty, _ => "\uE946"
    };

    private static void ApplyBrush(string key, Action<Brush> apply)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
            apply(brush);
    }
}
