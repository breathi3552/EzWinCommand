using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;
using EzWin.Protocol;

namespace EzWin.Desktop.Views;

public class DevicePairingView : UserControl
{
    private readonly DevicePairingViewModel _vm;
    private readonly Border _connectionInfoCard;
    private readonly TextBlock _serverHostText;
    private readonly TextBlock _lanUrlsText;
    private readonly Border _activePairingCard;
    private readonly TextBlock _codeText;
    private readonly TextBlock _pairInfoText;
    private readonly StackPanel _devicesListPanel;
    private readonly TextBlock _statusBlock;

    public DevicePairingView(DevicePairingViewModel vm)
    {
        _vm = vm;

        var mainPanel = new StackPanel { Margin = new Thickness(16) };

        var header = new TextBlock
        {
            Text = "设备配对与访问控制",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 16)
        };
        mainPanel.Children.Add(header);

        // 1. Server Connection Info (LAN) Card
        _connectionInfoCard = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightSteelBlue),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(255, 248, 250, 252)),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 16)
        };

        var connStack = new StackPanel();
        connStack.Children.Add(new TextBlock
        {
            Text = "服务端连接信息 (局域网)",
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _serverHostText = new TextBlock
        {
            Text = "主机地址: --",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.DarkSlateBlue),
            Margin = new Thickness(0, 0, 0, 4)
        };
        connStack.Children.Add(_serverHostText);

        _lanUrlsText = new TextBlock
        {
            Text = "正在连接服务端...",
            FontSize = 12,
            Foreground = new SolidColorBrush(Colors.DimGray),
            TextWrapping = TextWrapping.Wrap
        };
        connStack.Children.Add(_lanUrlsText);

        _connectionInfoCard.Child = connStack;
        mainPanel.Children.Add(_connectionInfoCard);

        // 2. Active Pairing Card
        _activePairingCard = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.SteelBlue),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(255, 240, 248, 255)),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 16)
        };

        var cardStack = new StackPanel();
        cardStack.Children.Add(new TextBlock
        {
            Text = "待处理配对请求",
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var requestPicker = new ComboBox
        {
            Header = "选择配对请求",
            DisplayMemberPath = nameof(AdminPairingRequestDto.DeviceName),
            SelectedValuePath = nameof(AdminPairingRequestDto.PairingId),
            ItemsSource = _vm.PairingRequests,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        requestPicker.SelectionChanged += (_, _) =>
        {
            if (requestPicker.SelectedItem is AdminPairingRequestDto request && request.PairingId != _vm.CurrentPairingId)
                _vm.SelectRequest(request);
        };
        cardStack.Children.Add(requestPicker);

        _codeText = new TextBlock
        {
            Text = "- - - -",
            FontSize = 48,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Colors.DarkBlue),
            Margin = new Thickness(0, 4, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        cardStack.Children.Add(_codeText);

        _pairInfoText = new TextBlock
        {
            Text = "当前无待处理配对请求。请在手机端打开 EzWinCommand 并发起配对。",
            Foreground = new SolidColorBrush(Colors.DimGray),
            Margin = new Thickness(0, 0, 0, 8)
        };
        cardStack.Children.Add(_pairInfoText);

        var btnCancelPairing = new Button
        {
            Content = "取消配对请求",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 4, 8, 4)
        };
        btnCancelPairing.Click += async (_, _) => await _vm.CancelActivePairingAsync();
        cardStack.Children.Add(btnCancelPairing);

        _activePairingCard.Child = cardStack;
        mainPanel.Children.Add(_activePairingCard);

        // 3. Paired Devices List
        var devHeaderStack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        devHeaderStack.Children.Add(new TextBlock
        {
            Text = "已配对设备",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        var btnRefresh = new Button
        {
            Content = "刷新列表",
            Margin = new Thickness(12, 0, 0, 0),
            Padding = new Thickness(8, 2, 8, 2)
        };
        btnRefresh.Click += async (_, _) => await _vm.InitializeAsync();
        devHeaderStack.Children.Add(btnRefresh);

        mainPanel.Children.Add(devHeaderStack);

        _devicesListPanel = new StackPanel();
        mainPanel.Children.Add(_devicesListPanel);

        // Status block
        _statusBlock = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Colors.DarkSlateGray),
            TextWrapping = TextWrapping.Wrap
        };
        mainPanel.Children.Add(_statusBlock);

        Content = new ScrollViewer { Content = mainPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        void UpdatePairingView()
        {
            requestPicker.Visibility = _vm.PairingRequests.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            requestPicker.SelectedValue = _vm.CurrentPairingId;
            btnCancelPairing.Visibility = _vm.CurrentPairingId != null ? Visibility.Visible : Visibility.Collapsed;
            btnCancelPairing.IsEnabled = !_vm.IsLoading;
            btnRefresh.IsEnabled = !_vm.IsLoading;
            UpdatePairingCard();
        }

        void OnUrlsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateServerConnectionInfo();
        void OnDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RefreshDevices();
        void OnRequestsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdatePairingView();
        void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(_vm.ServerDisplayName) or nameof(_vm.ServerPort))
                UpdateServerConnectionInfo();
            if (e.PropertyName == nameof(_vm.StatusMessage))
                _statusBlock.Text = _vm.StatusMessage ?? string.Empty;
            else
                UpdatePairingView();
        }

        Loaded += (_, _) =>
        {
            _vm.LanConnectionUrls.CollectionChanged += OnUrlsChanged;
            requestPicker.ItemsSource = _vm.PairingRequests;
            _vm.PairedDevices.CollectionChanged += OnDevicesChanged;
            _vm.PairingRequests.CollectionChanged += OnRequestsChanged;
            _vm.PropertyChanged += OnModelChanged;
            _statusBlock.Text = _vm.StatusMessage ?? string.Empty;
            UpdateServerConnectionInfo();
            UpdatePairingView();
            RefreshDevices();
        };
        Unloaded += (_, _) =>
        {
            _vm.LanConnectionUrls.CollectionChanged -= OnUrlsChanged;
            _vm.PairedDevices.CollectionChanged -= OnDevicesChanged;
            _vm.PairingRequests.CollectionChanged -= OnRequestsChanged;
            _vm.PropertyChanged -= OnModelChanged;
            requestPicker.ItemsSource = null;
        };
    }

    private void UpdateServerConnectionInfo()
    {
        var host = string.IsNullOrWhiteSpace(_vm.ServerDisplayName) ? "EzWin PC" : _vm.ServerDisplayName;
        _serverHostText.Text = $"主机名: {host} (端口 {_vm.ServerPort})";

        if (_vm.LanConnectionUrls.Count > 0)
        {
            _lanUrlsText.Text = $"局域网访问地址: {string.Join("  |  ", _vm.LanConnectionUrls)}";
        }
        else
        {
            _lanUrlsText.Text = "尚未取得局域网地址。请确认后台服务和电脑的网络连接。";
        }
    }

    private void UpdatePairingCard()
    {
        var code = _vm.CurrentPairingCode;
        _codeText.Visibility = _vm.HasActivePairing ? Visibility.Visible : Visibility.Collapsed;
        _codeText.Text = code is { Length: 4 } ? $"{code[0]}  {code[1]}  {code[2]}  {code[3]}" : string.Empty;
        if (_vm.LockedSeconds > 0)
            _pairInfoText.Text = $"请求设备：{_vm.CurrentPairingDeviceName}  |  已锁定，{_vm.LockedSeconds} 秒后可重试。";
        else if (_vm.HasActivePairing)
            _pairInfoText.Text = $"请求设备：{_vm.CurrentPairingDeviceName}  |  有效时间剩余：{_vm.RemainingSeconds} 秒";
        else
            _pairInfoText.Text = "当前无可用配对码。请在手机端打开 EzWinCommand 并发起配对。";
    }

    private void RefreshDevices()
    {
        _devicesListPanel.Children.Clear();
        if (_vm.PairedDevices.Count == 0)
        {
            _devicesListPanel.Children.Add(new TextBlock
            {
                Text = "暂无已授权设备。",
                Foreground = new SolidColorBrush(Colors.Gray),
                Margin = new Thickness(0, 8, 0, 0)
            });
            return;
        }

        foreach (var dev in _vm.PairedDevices)
        {
            var itemBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.LightGray),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6),
                Background = new SolidColorBrush(Colors.White)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = dev.DeviceName,
                FontWeight = FontWeights.Bold
            });
            info.Children.Add(new TextBlock
            {
                Text = $"设备 ID: {dev.DeviceId} | 配对时间: {dev.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}" + (dev.LastSeenAt != default ? $" | 最后活动: {dev.LastSeenAt.ToLocalTime():yyyy-MM-dd HH:mm}" : ""),
                Foreground = new SolidColorBrush(Colors.DarkGray),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(info, 0);
            row.Children.Add(info);

            var actions = new StackPanel { Orientation = Orientation.Horizontal };

            var btnRename = new Button
            {
                Content = "重命名",
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(6, 2, 6, 2)
            };
            btnRename.Click += async (_, _) =>
            {
                if (XamlRoot != null)
                {
                    var txt = new TextBox { Text = dev.DeviceName, Margin = new Thickness(0, 8, 0, 0) };
                    var dialog = new ContentDialog
                    {
                        Title = "重命名设备",
                        Content = txt,
                        PrimaryButtonText = "确认",
                        CloseButtonText = "取消",
                        XamlRoot = XamlRoot
                    };
                    var res = await dialog.ShowAsync();
                    if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(txt.Text))
                    {
                        await _vm.RenameDeviceAsync(dev.DeviceId, txt.Text.Trim());
                    }
                }
            };
            actions.Children.Add(btnRename);

            var btnRevoke = new Button
            {
                Content = "撤销授权",
                Padding = new Thickness(6, 2, 6, 2)
            };
            btnRevoke.Click += async (_, _) =>
            {
                if (XamlRoot != null)
                {
                    var dialog = new ContentDialog
                    {
                        Title = "确认撤销设备授权",
                        Content = $"确定要撤销设备【{dev.DeviceName}】的访问授权吗？撤销后该设备将无法控制本机。",
                        PrimaryButtonText = "确认撤销",
                        CloseButtonText = "取消",
                        XamlRoot = XamlRoot
                    };
                    var res = await dialog.ShowAsync();
                    if (res == ContentDialogResult.Primary)
                    {
                        await _vm.RevokeDeviceAsync(dev.DeviceId);
                    }
                }
            };
            actions.Children.Add(btnRevoke);

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            itemBorder.Child = row;
            _devicesListPanel.Children.Add(itemBorder);
        }
    }
}
