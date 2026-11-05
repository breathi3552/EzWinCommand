# 20 — WinUI 3 桌面端进程启动加固（XamlCheckProcessRequirements、XamlControlsResources）与非阻塞秒开主窗口

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户双击启动 EzWin.Desktop.exe 时，进程前置完成 WinAppSDK 运行时校验并挂载 XamlControlsResources 控件样式字典，不再在 Main() 中同步阻塞等待后台宿主 10 秒，而是在 1 秒内秒开主窗口，在后台异步执行宿主探活/自动拉起，并在主窗口左侧导航栏底部实时展示宿主连接状态（连接中 / 在线 127.0.0.1:8080 / 离线一键重连）。

**前置依赖：** 18 — EzWin.Host 真实 Kestrel 端口绑定（0.0.0.0:8080）与 /api/v3/identity 局域网 IP/端口真实暴露

**状态：** ready-for-agent

- [ ] `src/EzWin.Desktop/Program.cs` 在 `Application.Start` 前调用 `[DllImport("Microsoft.ui.xaml.dll")] XamlCheckProcessRequirements()`，移除 `Main()` 中同步阻塞的 `EnsureHostRunningAsync().GetAwaiter().GetResult()`。
- [ ] `src/EzWin.Desktop/App.cs` 在初始化时尝试加载 `Microsoft.UI.Xaml.Controls.XamlControlsResources` 并注册 `UnhandledException` 日志保护。
- [ ] `MainWindowViewModel` 新增 `ConnectionStatusText`、`IsConnected`、`IsConnecting` 属性与 `ReconnectCommand`/`InitializeAsync` 异步探活拉起逻辑；`MainWindow` 左侧边栏底部显示实时连接状态徽章与“重连”按钮。
