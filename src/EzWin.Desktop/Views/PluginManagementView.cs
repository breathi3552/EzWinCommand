using Windows.UI;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.ViewModels;

namespace EzWin.Desktop.Views;

public class PluginManagementView : UserControl
{
    private readonly PluginManagementViewModel _vm;
    private readonly StackPanel _listPanel;
    private readonly TextBox _configBox;
    private readonly ScrollViewer _formScrollViewer;
    private readonly StackPanel _formPanel;
    private readonly TextBlock _statusBlock;
    private readonly TextBlock _configTitle;
    private bool _isJsonMode;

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
            Text = "插件与扩展管理",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(header, 0);
        mainGrid.Children.Add(header);

        var topBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

        var btnOpenDir = new Button
        {
            Content = "打开插件目录",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnOpenDir.Click += (_, _) => _vm.OpenPluginsDirectory();
        topBar.Children.Add(btnOpenDir);

        var btnImport = new Button
        {
            Content = "导入 .ezplugin 插件包",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnImport.Click += async (_, _) =>
        {
            var selectedFile = NativeFileDialog.ShowOpenFileDialog("选择插件包", "*.ezplugin;*.zip");
            if (!string.IsNullOrWhiteSpace(selectedFile) && File.Exists(selectedFile))
            {
                using var stream = File.OpenRead(selectedFile);
                await _vm.ImportPluginAsync(stream, Path.GetFileName(selectedFile));
            }
        };
        topBar.Children.Add(btnImport);

        var btnRefresh = new Button
        {
            Content = "刷新列表",
            Padding = new Thickness(12, 4, 12, 4)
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
        // Visual form view
        _formPanel = new StackPanel { Margin = new Thickness(0, 0, 4, 8) };
        _formScrollViewer = new ScrollViewer
        {
            Height = 280,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _formPanel,
            Visibility = Visibility.Visible
        };

        // Raw JSON view
        _configBox = new TextBox
        {
            Height = 280,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            Text = _vm.CurrentConfigJson,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed
        };
        _configBox.TextChanged += (_, _) =>
        {
            if (_isJsonMode)
            {
                _vm.CurrentConfigJson = _configBox.Text;
            }
        };

        var configHeaderGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        configHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        configHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _configTitle = new TextBlock
        {
            Text = "插件配置",
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_configTitle, 0);
        configHeaderGrid.Children.Add(_configTitle);

        var modeStack = new StackPanel { Orientation = Orientation.Horizontal };
        var btnFormMode = new Button
        {
            Content = "表单配置",
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 4, 0),
            FontSize = 12
        };
        var btnJsonMode = new Button
        {
            Content = "高级 JSON",
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 12
        };

        btnFormMode.Click += (_, _) =>
        {
            _isJsonMode = false;
            _configBox.Visibility = Visibility.Collapsed;
            _formScrollViewer.Visibility = Visibility.Visible;
            _vm.SyncJsonToForm();
            RenderConfigForm();
        };

        btnJsonMode.Click += (_, _) =>
        {
            _isJsonMode = true;
            _vm.SyncFormToJson();
            _configBox.Text = _vm.CurrentConfigJson;
            _formScrollViewer.Visibility = Visibility.Collapsed;
            _configBox.Visibility = Visibility.Visible;
        };

        modeStack.Children.Add(btnFormMode);
        modeStack.Children.Add(btnJsonMode);
        Grid.SetColumn(modeStack, 1);
        configHeaderGrid.Children.Add(modeStack);

        configPanel.Children.Add(configHeaderGrid);

        configPanel.Children.Add(_formScrollViewer);
        configPanel.Children.Add(_configBox);
        var configButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 0)
        };

        var btnLoadDefault = new Button
        {
            Content = "重置为规范默认",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnLoadDefault.Click += (_, _) =>
        {
            _vm.ApplyDefaultConfigTemplate();
            if (!_isJsonMode)
            {
                RenderConfigForm();
            }
        };
        configButtons.Children.Add(btnLoadDefault);

        var btnSaveConfig = new Button
        {
            Content = "保存配置",
            Padding = new Thickness(12, 4, 12, 4)
        };
        btnSaveConfig.Click += async (_, _) =>
        {
            if (_vm.SelectedPlugin != null)
            {
                if (!_isJsonMode)
                {
                    _vm.SyncFormToJson();
                }
                await _vm.SavePluginConfigAsync(_vm.SelectedPlugin.Id, _vm.CurrentConfigJson);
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
                if (_isJsonMode)
                {
                    _configBox.Text = _vm.CurrentConfigJson;
                }
                else
                {
                    RenderConfigForm();
                }
            }
            if (e.PropertyName == nameof(_vm.SelectedPlugin))
            {
                _configTitle.Text = _vm.SelectedPlugin != null ? $"插件配置：{_vm.SelectedPlugin.Name}" : "插件配置";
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

            var titleStack = new StackPanel { Orientation = Orientation.Horizontal };
            titleStack.Children.Add(new TextBlock
            {
                Text = $"{p.Name} ({p.Id})",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 8, 0)
            });

            if (p.IsBundled)
            {
                var bundledBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 238, 242, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 199, 210, 254)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                bundledBadge.Child = new TextBlock
                {
                    Text = "系统内置",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 67, 56, 202))
                };
                titleStack.Children.Add(bundledBadge);
            }
            info.Children.Add(titleStack);

            var statusDesc = $"版本: {p.Version} | 状态: {(p.IsEnabled ? "已启用" : "已禁用")}";
            if (p.HasStagingUpdate) statusDesc += " [已暂存更新，等待服务重启生效]";
            if (p.IsPendingDelete) statusDesc += " [已标记删除，等待服务重启清理]";

            info.Children.Add(new TextBlock
            {
                Text = statusDesc,
                Foreground = new SolidColorBrush(Colors.DarkGray),
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(info, 0);
            row.Children.Add(info);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var chkEnable = new CheckBox
            {
                Content = "启用",
                IsChecked = p.IsEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            chkEnable.Click += async (_, _) => await _vm.TogglePluginEnableAsync(p.Id, chkEnable.IsChecked == true);
            actions.Children.Add(chkEnable);

            var btnConfig = new Button
            {
                Content = "配置",
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(8, 2, 8, 2)
            };
            btnConfig.Click += async (_, _) =>
            {
                _vm.SelectedPlugin = p;
                _configTitle.Text = $"插件配置：{p.Name}";
                await _vm.LoadPluginConfigAsync(p.Id);
                RenderConfigForm();
            };
            actions.Children.Add(btnConfig);

            var btnUninstall = new Button
            {
                Content = "卸载",
                Padding = new Thickness(8, 2, 8, 2),
                IsEnabled = !p.IsBundled
            };

            if (p.IsBundled)
            {
                ToolTipService.SetToolTip(btnUninstall, "系统核心内置插件不可卸载");
            }
            else
            {
                btnUninstall.Click += async (_, _) =>
                {
                    if (XamlRoot != null)
                    {
                        var dialog = new ContentDialog
                        {
                            Title = "确认卸载插件",
                            Content = $"确定要卸载插件【{p.Name}】({p.Id}) 吗？",
                            PrimaryButtonText = "确认卸载",
                            CloseButtonText = "取消",
                            XamlRoot = XamlRoot
                        };
                        var res = await dialog.ShowAsync();
                        if (res == ContentDialogResult.Primary)
                        {
                            await _vm.UninstallPluginAsync(p.Id);
                        }
                    }
                    else
                    {
                        await _vm.UninstallPluginAsync(p.Id);
                    }
                };
            }
            actions.Children.Add(btnUninstall);

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            itemBorder.Child = row;
            _listPanel.Children.Add(itemBorder);
        }
    }

    private void RenderConfigForm()
    {
        _formPanel.Children.Clear();

        if (_vm.SelectedPlugin == null)
        {
            _formPanel.Children.Add(new TextBlock
            {
                Text = "请在左侧插件列表中点击【配置】以查看和编辑插件选项。",
                Foreground = new SolidColorBrush(Colors.Gray),
                Margin = new Thickness(0, 12, 0, 0)
            });
            return;
        }

        if (_vm.ConfigFields.Count == 0)
        {
            _formPanel.Children.Add(new TextBlock
            {
                Text = "该插件无需配置参数（如需高级调试可切换至【高级 JSON】）。",
                Foreground = new SolidColorBrush(Colors.Gray),
                Margin = new Thickness(0, 12, 0, 0)
            });
            return;
        }

        foreach (var field in _vm.ConfigFields)
        {
            var fieldElement = CreateFieldControl(field);
            if (fieldElement != null)
            {
                _formPanel.Children.Add(fieldElement);
            }
        }
    }

    private UIElement? CreateFieldControl(ConfigFieldViewModel field)
    {
        switch (field)
        {
            case ConfigBooleanFieldViewModel bField:
            {
                var ts = new ToggleSwitch
                {
                    Header = bField.Label,
                    IsOn = bField.Value,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                ts.Toggled += (_, _) =>
                {
                    bField.Value = ts.IsOn;
                    _vm.SyncFormToJson();
                };
                return ts;
            }
            case ConfigEnumFieldViewModel eField:
            {
                var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                stack.Children.Add(new TextBlock { Text = eField.Label, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 0, 0, 2) });
                var cb = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                foreach (var opt in eField.Options)
                {
                    cb.Items.Add(opt);
                }
                cb.SelectedItem = eField.Value;
                cb.SelectionChanged += (_, _) =>
                {
                    if (cb.SelectedItem != null)
                    {
                        eField.Value = cb.SelectedItem.ToString() ?? string.Empty;
                        _vm.SyncFormToJson();
                    }
                };
                stack.Children.Add(cb);
                return stack;
            }
            case ConfigNumberFieldViewModel nField:
            {
                var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                stack.Children.Add(new TextBlock { Text = nField.Label, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 0, 0, 2) });
                var tb = new TextBox { Text = nField.Value.ToString() };
                tb.TextChanged += (_, _) =>
                {
                    if (double.TryParse(tb.Text, out var parsed))
                    {
                        nField.Value = parsed;
                        _vm.SyncFormToJson();
                    }
                };
                stack.Children.Add(tb);
                return stack;
            }
            case ConfigStringFieldViewModel sField:
            {
                var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                stack.Children.Add(new TextBlock { Text = sField.Label, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 0, 0, 2) });
                var tb = new TextBox { Text = sField.Value };
                tb.TextChanged += (_, _) =>
                {
                    sField.Value = tb.Text;
                    _vm.SyncFormToJson();
                };
                stack.Children.Add(tb);
                return stack;
            }
            case ConfigObjectArrayFieldViewModel objArrField:
            {
                var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 12) };

                var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var title = new TextBlock
                {
                    Text = $"{objArrField.Label} ({objArrField.Rows.Count} 项)",
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(title, 0);
                headerGrid.Children.Add(title);

                var btnAdd = new Button
                {
                    Content = "+ 添加新项",
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11
                };
                btnAdd.Click += (_, _) =>
                {
                    var newRow = objArrField.CreateRow();
                    objArrField.AddRow(newRow);
                    _vm.SyncFormToJson();
                    RenderConfigForm();
                };
                Grid.SetColumn(btnAdd, 1);
                headerGrid.Children.Add(btnAdd);

                stack.Children.Add(headerGrid);

                for (int i = 0; i < objArrField.Rows.Count; i++)
                {
                    var row = objArrField.Rows[i];
                    var rowBorder = new Border
                    {
                        BorderBrush = new SolidColorBrush(Colors.LightGray),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8),
                        Margin = new Thickness(0, 0, 0, 6),
                        Background = new SolidColorBrush(Color.FromArgb(255, 249, 250, 251))
                    };

                    var rowStack = new StackPanel();

                    var rowTop = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                    rowTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rowTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    rowTop.Children.Add(new TextBlock
                    {
                        Text = $"条目 #{i + 1}",
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Colors.DimGray)
                    });

                    var btnDel = new Button
                    {
                        Content = "删除",
                        Padding = new Thickness(6, 1, 6, 1),
                        FontSize = 11
                    };
                    btnDel.Click += (_, _) =>
                    {
                        objArrField.RemoveRow(row);
                        _vm.SyncFormToJson();
                        RenderConfigForm();
                    };
                    Grid.SetColumn(btnDel, 1);
                    rowTop.Children.Add(btnDel);

                    rowStack.Children.Add(rowTop);

                    foreach (var rf in row.Fields)
                    {
                        var rowFieldStack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
                        rowFieldStack.Children.Add(new TextBlock
                        {
                            Text = rf.Label,
                            FontSize = 11,
                            FontWeight = FontWeights.Medium,
                            Margin = new Thickness(0, 0, 0, 1)
                        });

                        if (rf.Key.Equals("executablePath", StringComparison.OrdinalIgnoreCase))
                        {
                            var pathGrid = new Grid();
                            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var tbPath = new TextBox { Text = rf.GetValue()?.ToString() ?? string.Empty, FontSize = 12 };
                            tbPath.TextChanged += (_, _) =>
                            {
                                rf.SetValue(tbPath.Text);
                                _vm.SyncFormToJson();
                            };
                            Grid.SetColumn(tbPath, 0);
                            pathGrid.Children.Add(tbPath);

                            var btnBrowse = new Button
                            {
                                Content = "浏览...",
                                Margin = new Thickness(4, 0, 0, 0),
                                Padding = new Thickness(8, 2, 8, 2),
                                FontSize = 11
                            };
                            btnBrowse.Click += (_, _) =>
                            {
                                var exeFile = NativeFileDialog.ShowOpenFileDialog("选择可执行文件", "*.exe;*.*");
                                if (!string.IsNullOrWhiteSpace(exeFile))
                                {
                                    tbPath.Text = exeFile;
                                    rf.SetValue(exeFile);
                                    var appName = System.IO.Path.GetFileNameWithoutExtension(exeFile);
                                    var nameField = row.Fields.FirstOrDefault(x => x.Key.Equals("name", StringComparison.OrdinalIgnoreCase));
                                    if (nameField != null && (string.IsNullOrWhiteSpace(nameField.GetValue()?.ToString()) || nameField.GetValue()?.ToString() == "新应用程序"))
                                    {
                                        nameField.SetValue(appName);
                                    }
                                    var procField = row.Fields.FirstOrDefault(x => x.Key.Equals("processName", StringComparison.OrdinalIgnoreCase));
                                    if (procField != null && string.IsNullOrWhiteSpace(procField.GetValue()?.ToString()))
                                    {
                                        procField.SetValue(appName);
                                    }
                                    var idField = row.Fields.FirstOrDefault(x => x.Key.Equals("id", StringComparison.OrdinalIgnoreCase));
                                    if (idField != null && (string.IsNullOrWhiteSpace(idField.GetValue()?.ToString()) || idField.GetValue()?.ToString()?.StartsWith("app-") == true))
                                    {
                                        var sanitizedId = System.Text.RegularExpressions.Regex.Replace(appName.ToLowerInvariant(), @"[^a-z0-9_-]", "-");
                                        idField.SetValue(string.IsNullOrWhiteSpace(sanitizedId) ? "app-" + Guid.NewGuid().ToString("N")[..6] : sanitizedId);
                                    }
                                    _vm.SyncFormToJson();
                                    RenderConfigForm();
                                }
                            };
                            Grid.SetColumn(btnBrowse, 1);
                            pathGrid.Children.Add(btnBrowse);

                            rowFieldStack.Children.Add(pathGrid);
                        }
                        else
                        {
                            var tb = new TextBox { Text = rf.GetValue()?.ToString() ?? string.Empty, FontSize = 12 };
                            tb.TextChanged += (_, _) =>
                            {
                                rf.SetValue(tb.Text);
                                _vm.SyncFormToJson();
                            };
                            rowFieldStack.Children.Add(tb);
                        }

                        rowStack.Children.Add(rowFieldStack);
                    }

                    rowBorder.Child = rowStack;
                    stack.Children.Add(rowBorder);
                }

                return stack;
            }
            default:
                return null;
        }
    }
}
