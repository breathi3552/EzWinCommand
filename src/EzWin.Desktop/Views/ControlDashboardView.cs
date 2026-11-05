using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class ControlDashboardView : UserControl
{
    private readonly ControlDashboardViewModel _vm;
    private readonly StackPanel _cardsPanel;

    public ControlDashboardView(ControlDashboardViewModel vm)
    {
        _vm = vm;

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _cardsPanel = new StackPanel { Margin = new Thickness(16) };

        var header = new TextBlock
        {
            Text = "Plugin Control Panel",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 16)
        };
        _cardsPanel.Children.Add(header);

        scroll.Content = _cardsPanel;
        Content = scroll;

        _vm.Cards.CollectionChanged += (_, _) => RefreshCards();
        RefreshCards();
    }

    private void RefreshCards()
    {
        while (_cardsPanel.Children.Count > 1)
        {
            _cardsPanel.Children.RemoveAt(1);
        }

        if (_vm.Cards.Count == 0)
        {
            _cardsPanel.Children.Add(new TextBlock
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

            if (card.VisualElement != null)
            {
                cardStack.Children.Add(card.VisualElement);
            }

            cardBorder.Child = cardStack;
            _cardsPanel.Children.Add(cardBorder);
        }
    }
}
