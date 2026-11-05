using Windows.Graphics;
using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly ContentControl _contentPresenter;
    private bool _isInitialized;

    public MainWindow(MainWindowViewModel vm)
    {
        _vm = vm;

        Title = "EzWinCommand Desktop";

        // Set window size via AppWindow
        try
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            appWindow?.Resize(new SizeInt32(920, 650));
        }
        catch
        {
            // AppWindow resize fallback
        }

        // When desktop window is closed, directly exit EzWin.Desktop process to release all UI memory
        // Background EzWin.Host continues running silently (architecture 5.1/5.2)
        Closed += (_, _) =>
        {
            Environment.Exit(0);
        };

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left Navigation Sidebar
        var sidebar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 245, 246, 248)),
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(12)
        };

        var navStack = new StackPanel();

        var appTitle = new TextBlock
        {
            Text = "EzWinCommand",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(4, 8, 4, 20)
        };
        navStack.Children.Add(appTitle);

        Button CreateNavButton(string title, DesktopNavigationPage page)
        {
            var btn = new Button
            {
                Content = title,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                FontSize = 14
            };
            btn.Click += async (_, _) =>
            {
                await _vm.NavigateToAsync(page);
                UpdateActiveView(page);
            };
            return btn;
        }

        navStack.Children.Add(CreateNavButton("Control Panel", DesktopNavigationPage.Dashboard));
        navStack.Children.Add(CreateNavButton("Plugins", DesktopNavigationPage.Plugins));
        navStack.Children.Add(CreateNavButton("Device Pairing", DesktopNavigationPage.Pairing));
        navStack.Children.Add(CreateNavButton("System Settings", DesktopNavigationPage.Settings));

        sidebar.Child = navStack;
        Grid.SetColumn(sidebar, 0);
        rootGrid.Children.Add(sidebar);

        // Right Content Area
        _contentPresenter = new ContentControl();
        Grid.SetColumn(_contentPresenter, 1);
        rootGrid.Children.Add(_contentPresenter);

        Content = rootGrid;

        Activated += async (_, _) =>
        {
            if (!_isInitialized)
            {
                _isInitialized = true;
                await _vm.InitializeAsync();
                UpdateActiveView(DesktopNavigationPage.Dashboard);
            }
        };
    }

    private void UpdateActiveView(DesktopNavigationPage page)
    {
        _contentPresenter.Content = page switch
        {
            DesktopNavigationPage.Dashboard => new ControlDashboardView(_vm.Dashboard),
            DesktopNavigationPage.Plugins => new PluginManagementView(_vm.Plugins),
            DesktopNavigationPage.Pairing => new DevicePairingView(_vm.Pairing),
            DesktopNavigationPage.Settings => new SystemSettingsView(_vm.Settings),
            _ => null
        };
    }
}
