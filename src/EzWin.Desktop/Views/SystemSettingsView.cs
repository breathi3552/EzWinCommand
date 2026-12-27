using System.Reflection;
using Windows.UI;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class SystemSettingsView : UserControl
{
    private readonly SystemSettingsViewModel _vm;
    private readonly CheckBox _chkStartup;
    private readonly TextBlock _startupPathText;
    private readonly TextBlock _portInfoText;
    private readonly TextBox _txtPort;
    private readonly TextBlock _envInfoText;
    private readonly Border _restartBanner;
    private readonly TextBlock _firewallStatusText;
    private readonly Button _btnUacFirewall;
    private readonly TextBox _logsBox;
    private readonly TextBlock _statusBlock;

    public SystemSettingsView(SystemSettingsViewModel vm)
    {
        _vm = vm;

        var mainPanel = new StackPanel { Margin = new Thickness(16) };

        var header = new TextBlock
        {
            Text = "系统设置与运行诊断",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 16)
        };
        mainPanel.Children.Add(header);

        // 1. Startup Group
        var startupBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Colors.White)
        };
        var startupStack = new StackPanel();
        startupStack.Children.Add(new TextBlock
        {
            Text = "Windows 开机登录自启动 (SYS-11)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _chkStartup = new CheckBox
        {
            Content = "在 Windows 用户登录时静默启动后台服务 (HKCU Run，仅托盘常驻)",
            IsChecked = _vm.IsStartupEnabled,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _chkStartup.Click += async (_, _) => await _vm.SetStartupAsync(_chkStartup.IsChecked == true);
        startupStack.Children.Add(_chkStartup);

        _startupPathText = new TextBlock
        {
            Text = $"当前注册启动路径: {_vm.ExecutablePath ?? "(未注册)"}",
            Foreground = new SolidColorBrush(Colors.DimGray),
            FontSize = 11
        };
        startupStack.Children.Add(_startupPathText);

        startupBorder.Child = startupStack;
        mainPanel.Children.Add(startupBorder);

        // 2. Port & Environment Group
        var portBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Colors.White)
        };
        var portStack = new StackPanel();
        portStack.Children.Add(new TextBlock
        {
            Text = "网络端口与运行模式 (SYS-02 ~ SYS-05)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _portInfoText = new TextBlock
        {
            Text = $"当前运行端口: {_vm.Port}  |  持久化配置端口: {_vm.ConfiguredPort}",
            Margin = new Thickness(0, 0, 0, 8)
        };
        portStack.Children.Add(_portInfoText);

        var portEditGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        portEditGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        portEditGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _txtPort = new TextBox
        {
            Text = _vm.ConfiguredPort.ToString(),
            PlaceholderText = "1 ~ 65535",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(_txtPort, 0);
        portEditGrid.Children.Add(_txtPort);

        var btnSavePort = new Button
        {
            Content = "保存端口修改",
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnSavePort.Click += async (_, _) =>
        {
            if (int.TryParse(_txtPort.Text, out var p))
            {
                await _vm.UpdatePortSettingsAsync(p);
            }
            else
            {
                _vm.StatusMessage = "请输入有效的 1~65535 数字端口号。";
            }
        };
        Grid.SetColumn(btnSavePort, 1);
        portEditGrid.Children.Add(btnSavePort);

        portStack.Children.Add(portEditGrid);

        // Restart notification banner
        var restartGrid = new Grid();
        restartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        restartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var restartText = new TextBlock
        {
            Text = "端口配置已修改，后台服务需重启以应用新端口监听。",
            Foreground = new SolidColorBrush(Colors.DarkOrange),
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(restartText, 0);
        restartGrid.Children.Add(restartText);

        var btnRestartHost = new Button
        {
            Content = "重启后台服务",
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnRestartHost.Click += async (_, _) => await _vm.RestartHostAndReconnectAsync();
        Grid.SetColumn(btnRestartHost, 1);
        restartGrid.Children.Add(btnRestartHost);

        _restartBanner = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 255, 251, 235)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 8),
            Child = restartGrid,
            Visibility = _vm.RequiresRestart ? Visibility.Visible : Visibility.Collapsed
        };
        portStack.Children.Add(_restartBanner);

        _envInfoText = new TextBlock
        {
            Text = $"运行模式: {(_vm.IsPortable ? "绿色便携模式 (Local Data)" : "标准安装模式 (%LocalAppData%)")}\n数据目录: {_vm.DataDirectory}",
            Foreground = new SolidColorBrush(Colors.DimGray),
            FontSize = 11,
            LineHeight = 18
        };
        portStack.Children.Add(_envInfoText);

        portBorder.Child = portStack;
        mainPanel.Children.Add(portBorder);

        // 3. Firewall Group
        var firewallBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Colors.White)
        };
        var fwStack = new StackPanel();
        fwStack.Children.Add(new TextBlock
        {
            Text = "Windows 防火墙入站规则 (SYS-12 ~ SYS-14)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _firewallStatusText = new TextBlock
        {
            Text = $"HTTP TCP 端口 ({_vm.Port}): {(_vm.TcpFirewallConfigured ? "已放行 (Private/LocalSubnet)" : "未配置/受限")}\nmDNS 服务发现 (UDP 5353): {(_vm.MdnsFirewallConfigured ? "已放行 (Private/LocalSubnet)" : "未配置/受限")}",
            Margin = new Thickness(0, 0, 0, 10),
            LineHeight = 20
        };
        fwStack.Children.Add(_firewallStatusText);

        var fwButtons = new StackPanel { Orientation = Orientation.Horizontal };

        var btnConfigFw = new Button
        {
            Content = "常规检测与配置防火墙",
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        btnConfigFw.Click += async (_, _) => await _vm.ConfigureFirewallAsync();
        fwButtons.Children.Add(btnConfigFw);

        _btnUacFirewall = new Button
        {
            Content = "申请管理员权限配置 (UAC)",
            Padding = new Thickness(12, 6, 12, 6)
        };
        _btnUacFirewall.Click += async (_, _) => await _vm.ConfigureFirewallWithUacAsync();
        fwButtons.Children.Add(_btnUacFirewall);

        fwStack.Children.Add(fwButtons);

        firewallBorder.Child = fwStack;
        mainPanel.Children.Add(firewallBorder);

        // 4. Log Viewer Group
        var logBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Colors.White)
        };
        var logStack = new StackPanel();

        var logHeaderGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        logHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        logHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var logTitle = new TextBlock
        {
            Text = "后台运行诊断日志 (host.log 尾部 200 行)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(logTitle, 0);
        logHeaderGrid.Children.Add(logTitle);

        var logActionStack = new StackPanel { Orientation = Orientation.Horizontal };

        var btnRefreshLogs = new Button
        {
            Content = "刷新日志",
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 12
        };
        btnRefreshLogs.Click += async (_, _) => await _vm.RefreshLogsAsync();
        logActionStack.Children.Add(btnRefreshLogs);

        var btnCopyLogs = new Button
        {
            Content = "复制全部",
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 12
        };
        btnCopyLogs.Click += (_, _) =>
        {
            try
            {
                var content = _vm.LogsContent;
                if (string.IsNullOrEmpty(content))
                {
                    _vm.StatusMessage = "暂无日志内容可复制。";
                    return;
                }

                var package = new DataPackage();
                package.SetText(content);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                _vm.StatusMessage = "日志内容已复制到剪贴板。";
            }
            catch (Exception ex)
            {
                _vm.StatusMessage = $"复制日志失败：{ex.Message}";
            }
        };
        logActionStack.Children.Add(btnCopyLogs);

        var btnOpenLogDir = new Button
        {
            Content = "打开日志目录",
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 12
        };
        btnOpenLogDir.Click += (_, _) => _vm.OpenLogsDirectory();
        logActionStack.Children.Add(btnOpenLogDir);

        Grid.SetColumn(logActionStack, 1);
        logHeaderGrid.Children.Add(logActionStack);

        logStack.Children.Add(logHeaderGrid);

        _logsBox = new TextBox
        {
            Height = 200,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Text = _vm.LogsContent
        };
        logStack.Children.Add(_logsBox);

        logBorder.Child = logStack;
        mainPanel.Children.Add(logBorder);

        // Status block
        _statusBlock = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = new SolidColorBrush(Colors.DarkSlateGray),
            TextWrapping = TextWrapping.Wrap
        };
        mainPanel.Children.Add(_statusBlock);
        var assembly = typeof(SystemSettingsView).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var stamp = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "BuiltAt");
        var builtAt = DateTimeOffset.Parse(stamp.Value!, System.Globalization.CultureInfo.InvariantCulture);
        mainPanel.Children.Add(new TextBlock
        {
            Text = $"版本 {version}　构建于 {builtAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}",
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            FontSize = 13
        });

        Content = new ScrollViewer { Content = mainPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        void UpdateView(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            _chkStartup.IsChecked = _vm.IsStartupEnabled;
            _startupPathText.Text = $"当前注册启动路径: {_vm.ExecutablePath ?? "(未注册)"}";
            _portInfoText.Text = $"当前运行端口: {_vm.Port}  |  持久化配置端口: {_vm.ConfiguredPort}";
            if (e.PropertyName is null or nameof(_vm.ConfiguredPort)) _txtPort.Text = _vm.ConfiguredPort.ToString();
            _envInfoText.Text = $"运行模式: {(_vm.IsPortable ? "绿色便携模式 (Local Data)" : "标准安装模式 (%LocalAppData%)")}\n数据目录: {_vm.DataDirectory}";
            _firewallStatusText.Text = $"HTTP TCP 端口 ({_vm.Port}): {(_vm.TcpFirewallConfigured ? "已放行 (Private/LocalSubnet)" : "未配置/受限")}\nmDNS 服务发现 (UDP 5353): {(_vm.MdnsFirewallConfigured ? "已放行 (Private/LocalSubnet)" : "未配置/受限")}";
            _restartBanner.Visibility = _vm.RequiresRestart ? Visibility.Visible : Visibility.Collapsed;
            _btnUacFirewall.Visibility = _vm.RequiresElevation ? Visibility.Visible : Visibility.Collapsed;
            btnSavePort.IsEnabled = btnRestartHost.IsEnabled = _chkStartup.IsEnabled =
                btnConfigFw.IsEnabled = _btnUacFirewall.IsEnabled = !_vm.IsLoading;
            if (e.PropertyName is null or nameof(_vm.LogsContent)) _logsBox.Text = _vm.LogsContent;
            if (e.PropertyName is null or nameof(_vm.StatusMessage)) _statusBlock.Text = _vm.StatusMessage ?? string.Empty;
        }
        Loaded += (_, _) =>
        {
            _vm.PropertyChanged += UpdateView;
            UpdateView(null, new System.ComponentModel.PropertyChangedEventArgs(null));
        };
        Unloaded += (_, _) => _vm.PropertyChanged -= UpdateView;
    }
}
