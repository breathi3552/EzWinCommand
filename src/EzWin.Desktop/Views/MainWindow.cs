using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    private readonly MainWindowViewModel _vm;
    private readonly ContentControl _contentPresenter;
    private readonly Border _pairingBanner;
    private readonly TextBlock _pairingBannerText;
    private readonly Dictionary<DesktopNavigationPage, UIElement> _views = new();
    private bool _isInitialized;

    public MainWindow(MainWindowViewModel vm)
    {
        _vm = vm;

        Title = "EzWinCommand 桌面管理中心";

        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        var scale = GetDpiForWindow(hWnd) / 96.0;
        var area = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary).WorkArea;
        appWindow.Resize(new SizeInt32(
            Math.Min((int)(960 * scale), area.Width),
            Math.Min((int)(680 * scale), area.Height)));

        void CloseFromHost() => DispatcherQueue.TryEnqueue(Close);
        _vm.RequestClose += CloseFromHost;

        var rootGrid = new Grid
        {
            RequestedTheme = ElementTheme.Light,
            Background = new SolidColorBrush(Colors.White)
        };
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

        var sidebarGrid = new Grid();
        sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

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
            btn.Click += async (_, _) => await _vm.NavigateToAsync(page);
            return btn;
        }

        navStack.Children.Add(CreateNavButton("控制面板", DesktopNavigationPage.Dashboard));
        navStack.Children.Add(CreateNavButton("插件管理", DesktopNavigationPage.Plugins));
        navStack.Children.Add(CreateNavButton("设备配对", DesktopNavigationPage.Pairing));
        navStack.Children.Add(CreateNavButton("系统设置", DesktopNavigationPage.Settings));

        Grid.SetRow(navStack, 0);
        sidebarGrid.Children.Add(navStack);

        // Connection Status Card at Sidebar Bottom
        var statusCard = new Border
        {
            Background = new SolidColorBrush(Colors.White),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 225, 228, 232)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 8, 0, 0)
        };

        var statusStack = new StackPanel();

        var statusHeader = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 4)
        };

        var statusDot = new TextBlock
        {
            Text = "●",
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var statusTitle = new TextBlock
        {
            Text = "服务连接状态",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        statusHeader.Children.Add(statusDot);
        statusHeader.Children.Add(statusTitle);

        var statusText = new TextBlock
        {
            Text = _vm.ConnectionStatusText,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var reconnectBtn = new Button
        {
            Content = "重新连接",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 4, 8, 4)
        };

        reconnectBtn.Click += async (_, _) =>
        {
            reconnectBtn.IsEnabled = false;
            try
            {
                await _vm.ReconnectAsync();
            }
            finally
            {
                reconnectBtn.IsEnabled = !_vm.IsConnecting;
            }
        };

        statusStack.Children.Add(statusHeader);
        statusStack.Children.Add(statusText);
        statusStack.Children.Add(reconnectBtn);
        statusCard.Child = statusStack;

        void UpdateConnectionStatusUi()
        {
            statusText.Text = _vm.ConnectionStatusText;
            reconnectBtn.IsEnabled = !_vm.IsConnecting;

            if (_vm.IsConnected)
            {
                var greenBrush = new SolidColorBrush(Color.FromArgb(255, 16, 124, 65));
                statusDot.Foreground = greenBrush;
                statusText.Foreground = greenBrush;
            }
            else if (_vm.IsConnecting)
            {
                statusDot.Foreground = new SolidColorBrush(Color.FromArgb(255, 216, 59, 1));
                statusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 120, 120, 120));
            }
            else
            {
                var redBrush = new SolidColorBrush(Color.FromArgb(255, 196, 43, 28));
                statusDot.Foreground = redBrush;
                statusText.Foreground = redBrush;
            }
        }

        UpdateConnectionStatusUi();

        Grid.SetRow(statusCard, 1);
        sidebarGrid.Children.Add(statusCard);

        sidebar.Child = sidebarGrid;
        Grid.SetColumn(sidebar, 0);
        rootGrid.Children.Add(sidebar);

        // Right Content Area (with Pairing Request Notification Banner at Top)
        var rightAreaGrid = new Grid();
        rightAreaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightAreaGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bannerGrid = new Grid { Margin = new Thickness(16, 12, 16, 0) };
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _pairingBannerText = new TextBlock
        {
            Text = _vm.PairingBannerText,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 30, 64, 175)),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_pairingBannerText, 0);
        bannerGrid.Children.Add(_pairingBannerText);

        var bannerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var btnViewPairing = new Button
        {
            Content = "查看配对请求",
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 6, 0),
            FontSize = 12
        };
        btnViewPairing.Click += async (_, _) => await _vm.NavigateToAsync(DesktopNavigationPage.Pairing);
        bannerActions.Children.Add(btnViewPairing);

        var btnCloseBanner = new Button
        {
            Content = "✕",
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 11
        };
        AutomationProperties.SetName(btnCloseBanner, "关闭配对请求提示");
        btnCloseBanner.Click += (_, _) => _vm.DismissPairingBanner();
        bannerActions.Children.Add(btnCloseBanner);

        Grid.SetColumn(bannerActions, 1);
        bannerGrid.Children.Add(bannerActions);

        _pairingBanner = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 239, 246, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 147, 197, 253)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(16, 12, 16, 0),
            Child = bannerGrid,
            Visibility = _vm.IsPairingBannerVisible ? Visibility.Visible : Visibility.Collapsed
        };
        Grid.SetRow(_pairingBanner, 0);
        rightAreaGrid.Children.Add(_pairingBanner);

        _contentPresenter = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        Grid.SetRow(_contentPresenter, 1);
        rightAreaGrid.Children.Add(_contentPresenter);

        Grid.SetColumn(rightAreaGrid, 1);
        rootGrid.Children.Add(rightAreaGrid);

        Content = rootGrid;

        void UpdateWindow(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(_vm.ConnectionStatusText) or nameof(_vm.IsConnected) or nameof(_vm.IsConnecting))
                UpdateConnectionStatusUi();
            else if (e.PropertyName is nameof(_vm.IsPairingBannerVisible) or nameof(_vm.PairingBannerText))
            {
                _pairingBanner.Visibility = _vm.IsPairingBannerVisible ? Visibility.Visible : Visibility.Collapsed;
                _pairingBannerText.Text = _vm.PairingBannerText;
            }
            else if (e.PropertyName == nameof(_vm.CurrentPage))
                UpdateActiveView(_vm.CurrentPage);
        }
        _vm.PropertyChanged += UpdateWindow;
        Closed += (_, _) =>
        {
            _vm.RequestClose -= CloseFromHost;
            _vm.PropertyChanged -= UpdateWindow;
            _contentPresenter.Content = null;
            _views.Clear();
            _vm.Dispose();
            (_vm.Client as IDisposable)?.Dispose();
            Application.Current.Exit();
        };
        UpdateActiveView(_vm.CurrentPage);

        Activated += async (_, _) =>
        {
            if (!_isInitialized)
            {
                _isInitialized = true;
                await _vm.InitializeAsync();
            }
        };
    }

    public void BringToFront()
    {
        try
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd != IntPtr.Zero)
            {
                ShowWindow(hWnd, SW_RESTORE);
                SetForegroundWindow(hWnd);
            }
        }
        catch { }
    }

    private void UpdateActiveView(DesktopNavigationPage page)
    {
        if (!_views.TryGetValue(page, out var view))
        {
            view = page switch
            {
                DesktopNavigationPage.Dashboard => new ControlDashboardView(_vm.Dashboard),
                DesktopNavigationPage.Plugins => new PluginManagementView(_vm.Plugins, WinRT.Interop.WindowNative.GetWindowHandle(this)),
                DesktopNavigationPage.Pairing => new DevicePairingView(_vm.Pairing),
                DesktopNavigationPage.Settings => new SystemSettingsView(_vm.Settings),
                _ => throw new ArgumentOutOfRangeException(nameof(page))
            };
            _views.Add(page, view);
        }
        _contentPresenter.Content = view;
    }
}
