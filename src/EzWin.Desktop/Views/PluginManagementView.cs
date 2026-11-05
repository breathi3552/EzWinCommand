using System.IO;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class PluginManagementView : UserControl
{
    private readonly PluginManagementViewModel _vm;
    private readonly StackPanel _listPanel;
    private readonly TextBox _configBox;
    private readonly TextBlock _statusBlock;

    public PluginManagementView(PluginManagementViewModel vm)
    {
        _vm = vm;

        var mainGrid = new Grid { Margin = new Thickness(16) };
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header & Actions
        var header = new TextBlock
        {
            Text = "Plugin Management",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(header, 0);
        mainGrid.Children.Add(header);

        var topBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

        var btnOpenDir = new Button
        {
            Content = "Open Plugins Folder",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(10, 4, 10, 4)
        };
        btnOpenDir.Click += (_, _) => _vm.OpenPluginsDirectory();
        topBar.Children.Add(btnOpenDir);

        var btnImport = new Button
        {
            Content = "Import .ezplugin Package",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(10, 4, 10, 4)
        };
        btnImport.Click += async (_, _) =>
        {
            var selectedFile = NativeFileDialog.ShowOpenFileDialog("Select Plugin Package");
            if (!string.IsNullOrWhiteSpace(selectedFile) && File.Exists(selectedFile))
            {
                using var stream = File.OpenRead(selectedFile);
                await _vm.ImportPluginAsync(stream, Path.GetFileName(selectedFile));
            }
        };
        topBar.Children.Add(btnImport);

        var btnRefresh = new Button
        {
            Content = "Refresh",
            Padding = new Thickness(10, 4, 10, 4)
        };
        btnRefresh.Click += async (_, _) => await _vm.InitializeAsync();
        topBar.Children.Add(btnRefresh);

        Grid.SetRow(topBar, 1);
        mainGrid.Children.Add(topBar);

        // Center: 2 Columns (Plugins list, Config editor)
        var centerGrid = new Grid();
        centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _listPanel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        scroll.Content = _listPanel;
        Grid.SetColumn(scroll, 0);
        centerGrid.Children.Add(scroll);

        // Config editor panel
        var configPanel = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        configPanel.Children.Add(new TextBlock
        {
            Text = "Plugin Configuration (JSON)",
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 4)
        });

        _configBox = new TextBox
        {
            Height = 260,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            Text = _vm.CurrentConfigJson,
            Margin = new Thickness(0, 0, 0, 8)
        };
        configPanel.Children.Add(_configBox);

        var configButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 0)
        };

        var btnLoadDefault = new Button
        {
            Content = "Load Default Template",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnLoadDefault.Click += (_, _) => _vm.ApplyDefaultConfigTemplate();
        configButtons.Children.Add(btnLoadDefault);

        var btnSaveConfig = new Button
        {
            Content = "Save Configuration",
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnSaveConfig.Click += async (_, _) =>
        {
            if (_vm.SelectedPlugin != null)
            {
                await _vm.SavePluginConfigAsync(_vm.SelectedPlugin.Id, _configBox.Text);
            }
        };
        configButtons.Children.Add(btnSaveConfig);

        configPanel.Children.Add(configButtons);

        Grid.SetColumn(configPanel, 1);
        centerGrid.Children.Add(configPanel);

        Grid.SetRow(centerGrid, 2);
        mainGrid.Children.Add(centerGrid);

        // Bottom status
        _statusBlock = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Colors.DarkSlateGray)
        };
        Grid.SetRow(_statusBlock, 3);
        mainGrid.Children.Add(_statusBlock);

        Content = mainGrid;

        _vm.Plugins.CollectionChanged += (_, _) => RefreshList();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_vm.CurrentConfigJson))
            {
                _configBox.Text = _vm.CurrentConfigJson;
            }
            if (e.PropertyName == nameof(_vm.StatusMessage))
            {
                _statusBlock.Text = _vm.StatusMessage ?? string.Empty;
            }
        };

        RefreshList();
    }

    private void RefreshList()
    {
        _listPanel.Children.Clear();
        foreach (var p in _vm.Plugins)
        {
            var itemBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.LightGray),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 8),
                Background = new SolidColorBrush(Colors.White)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = $"{p.Name} ({p.Id})",
                FontWeight = FontWeights.Bold
            });
            info.Children.Add(new TextBlock
            {
                Text = $"Version: {p.Version} | Status: {p.Status}" + (p.HasStagingUpdate ? " [Staged update pending restart]" : "") + (p.IsPendingDelete ? " [Uninstall pending restart]" : ""),
                Foreground = new SolidColorBrush(Colors.DarkGray),
                FontSize = 11
            });
            Grid.SetColumn(info, 0);
            row.Children.Add(info);

            var actions = new StackPanel { Orientation = Orientation.Horizontal };

            var chkEnable = new CheckBox
            {
                Content = "Enabled",
                IsChecked = p.IsEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            chkEnable.Click += async (_, _) => await _vm.TogglePluginEnableAsync(p.Id, chkEnable.IsChecked == true);
            actions.Children.Add(chkEnable);

            var btnConfig = new Button
            {
                Content = "Config",
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(6, 2, 6, 2)
            };
            btnConfig.Click += async (_, _) =>
            {
                _vm.SelectedPlugin = p;
                await _vm.LoadPluginConfigAsync(p.Id);
            };
            actions.Children.Add(btnConfig);

            var btnUninstall = new Button
            {
                Content = "Uninstall",
                Padding = new Thickness(6, 2, 6, 2)
            };
            btnUninstall.Click += async (_, _) => await _vm.UninstallPluginAsync(p.Id);
            actions.Children.Add(btnUninstall);

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            itemBorder.Child = row;
            _listPanel.Children.Add(itemBorder);
        }
    }
}
