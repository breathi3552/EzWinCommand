using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class ControlDashboardView : UserControl
{
    private readonly ControlDashboardViewModel _vm;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly StackPanel _cardsContainer;

    public ControlDashboardView(ControlDashboardViewModel vm)
    {
        _vm = vm;

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var rootPanel = new StackPanel { Margin = new Thickness(16) };

        var header = new TextBlock
        {
            Text = "Plugin Control Panel",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 16)
        };
        rootPanel.Children.Add(header);

        // Error banner
        var bannerGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };

        _errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 153, 27, 27)), // #991B1B
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(_errorText, 0);
        bannerGrid.Children.Add(_errorText);

        var dismissBtn = new Button
        {
            Content = "Dismiss",
            VerticalAlignment = VerticalAlignment.Center
        };
        dismissBtn.Click += (_, _) => _vm.DismissError();
        Grid.SetColumn(dismissBtn, 1);
        bannerGrid.Children.Add(dismissBtn);

        _errorBanner = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 254, 242, 242)), // #FEF2F2
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68)),    // #EF4444
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 16),
            Visibility = Visibility.Collapsed,
            Child = bannerGrid
        };
        rootPanel.Children.Add(_errorBanner);

        _cardsContainer = new StackPanel();
        rootPanel.Children.Add(_cardsContainer);

        scroll.Content = rootPanel;
        Content = scroll;

        UpdateErrorBanner();

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(_vm.HasError) or nameof(_vm.LastErrorMessage))
            {
                if (DispatcherQueue != null)
                {
                    DispatcherQueue.TryEnqueue(UpdateErrorBanner);
                }
                else
                {
                    UpdateErrorBanner();
                }
            }
        };

        _vm.Cards.CollectionChanged += (_, _) =>
        {
            if (DispatcherQueue != null)
            {
                DispatcherQueue.TryEnqueue(RefreshCards);
            }
            else
            {
                RefreshCards();
            }
        };
        RefreshCards();
    }

    private void UpdateErrorBanner()
    {
        if (_vm.HasError)
        {
            _errorText.Text = _vm.LastErrorMessage ?? string.Empty;
            _errorBanner.Visibility = Visibility.Visible;
        }
        else
        {
            _errorBanner.Visibility = Visibility.Collapsed;
            _errorText.Text = string.Empty;
        }
    }

    private void RefreshCards()
    {
        _cardsContainer.Children.Clear();

        if (_vm.Cards.Count == 0)
        {
            _cardsContainer.Children.Add(new TextBlock
            {
                Text = "No active plugins loaded. Enable plugins in the Plugin Management tab.",
                Foreground = new SolidColorBrush(Colors.Gray),
                Margin = new Thickness(0, 16, 0, 0)
            });
            return;
        }

        foreach (var card in _vm.Cards)
        {
            var cardBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.LightGray),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 12),
                Background = new SolidColorBrush(Colors.White)
            };

            var cardStack = new StackPanel();
            var title = new TextBlock
            {
                Text = $"{card.PluginName} (v{card.Version})",
                FontWeight = FontWeights.Bold,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 8)
            };
            cardStack.Children.Add(title);

            if (card.VisualElement == null && card.UiModel != null)
            {
                card.VisualElement = DeclarativeUiEngine.CreateWinUiElement(card.UiModel);
            }

            if (card.VisualElement != null)
            {
                if (card.VisualElement is FrameworkElement fe && fe.Parent is Panel p)
                {
                    p.Children.Remove(fe);
                }
                cardStack.Children.Add(card.VisualElement);
            }

            cardBorder.Child = cardStack;
            _cardsContainer.Children.Add(cardBorder);
        }
    }
}
