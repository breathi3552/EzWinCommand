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
    private readonly TextBlock _firewallStatusText;
    private readonly TextBlock _statusBlock;

    public SystemSettingsView(SystemSettingsViewModel vm)
    {
        _vm = vm;

        var mainPanel = new StackPanel { Margin = new Thickness(16) };

        var header = new TextBlock
        {
            Text = "System Integration Settings",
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
            Padding = new Thickness(12)
        };
        var startupStack = new StackPanel();
        startupStack.Children.Add(new TextBlock
        {
            Text = "Windows Startup (SYS-11)",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _chkStartup = new CheckBox
        {
            Content = "Launch EzWinCommand Host silently on Windows login (HKCU Run)",
            IsChecked = _vm.IsStartupEnabled,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _chkStartup.Click += async (_, _) => await _vm.SetStartupAsync(_chkStartup.IsChecked == true);
        startupStack.Children.Add(_chkStartup);

        _startupPathText = new TextBlock
        {
            Text = $"Registered Path: {_vm.ExecutablePath ?? "(None)"}",
            Foreground = new SolidColorBrush(Colors.DimGray),
            FontSize = 11
        };
        startupStack.Children.Add(_startupPathText);

        startupBorder.Child = startupStack;
        mainPanel.Children.Add(startupBorder);

        // 2. Firewall Group
        var firewallBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Colors.LightGray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(12)
        };
        var fwStack = new StackPanel();
        fwStack.Children.Add(new TextBlock
        {
            Text = "Windows Firewall Configuration (SYS-12 ~ SYS-14)",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        _firewallStatusText = new TextBlock
        {
            Text = $"TCP Port ({_vm.Port}): {(_vm.TcpFirewallConfigured ? "Allowed" : "Not configured")}\nmDNS Discovery (UDP 5353): {(_vm.MdnsFirewallConfigured ? "Allowed" : "Not configured")}",
            Margin = new Thickness(0, 0, 0, 12),
            LineHeight = 20
        };
        fwStack.Children.Add(_firewallStatusText);

        var btnConfigFw = new Button
        {
            Content = "Configure Inbound Firewall Rules (Private/LocalSubnet)",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6)
        };
        btnConfigFw.Click += async (_, _) => await _vm.ConfigureFirewallAsync();
        fwStack.Children.Add(btnConfigFw);

        firewallBorder.Child = fwStack;
        mainPanel.Children.Add(firewallBorder);

        // Status block
        _statusBlock = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Colors.DarkSlateGray),
            TextWrapping = TextWrapping.Wrap
        };
        mainPanel.Children.Add(_statusBlock);

        Content = new ScrollViewer { Content = mainPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _vm.PropertyChanged += (_, e) =>
        {
            _chkStartup.IsChecked = _vm.IsStartupEnabled;
            _startupPathText.Text = $"Registered Path: {_vm.ExecutablePath ?? "(None)"}";
            _firewallStatusText.Text = $"TCP Port ({_vm.Port}): {(_vm.TcpFirewallConfigured ? "Allowed" : "Not configured")}\nmDNS Discovery (UDP 5353): {(_vm.MdnsFirewallConfigured ? "Allowed" : "Not configured")}";
            if (e.PropertyName == nameof(_vm.StatusMessage))
            {
                _statusBlock.Text = _vm.StatusMessage ?? string.Empty;
                _statusBlock.Foreground = _vm.RequiresElevation ? new SolidColorBrush(Colors.Firebrick) : new SolidColorBrush(Colors.DarkSlateGray);
            }
        };
    }
}
