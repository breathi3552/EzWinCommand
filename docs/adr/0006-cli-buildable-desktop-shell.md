# 桌面管理端采用纯 CLI SDK 可编译的 WinUI 3（Microsoft.WindowsAppSDK 非打包自包含模式）独立进程宿主

- **状态：** Accepted

EzWinCommand 的 Windows 端采用“常驻轻量后台宿主（`EzWin.Host`）+ 按需启动独立桌面管理进程（`EzWin.Desktop`）”双进程拓扑。`EzWin.Desktop` 采用真实的 **WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式）** 视图层承载四大管理页面与 11 组件 `DeclarativeUiEngine`。

通过在 MSBuild 配置中显式声明：
- `<TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>`
- `<TargetPlatformMinVersion>10.0.17763.0</TargetPlatformMinVersion>`
- `<RuntimeIdentifier>win-x64</RuntimeIdentifier>`
- `<UseWinUI>true</UseWinUI>`
- `<WindowsPackageType>None</WindowsPackageType>`
- `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>`
- `<EnableMsixTooling>false</EnableMsixTooling>`
- `<EnableCoreMrtTooling>false</EnableCoreMrtTooling>`
- `<EnablePriGeneration>false</EnablePriGeneration>`

彻底跳过了仅在完整 Visual Studio 环境下依赖的 MRT/MSIX 专属打包任务，从而在纯 CLI `.NET 8 SDK` 下实现 1~2 秒内零错误编译与构建真实的 `Microsoft.UI.Xaml` 原生 WinUI 3 桌面应用。同时维持了关闭管理窗口即彻底退出桌面进程、常驻后台零 UI 内存开销的优异体验。

## Consequences

1. `EzWin.Desktop` 完全使用真实的 WinUI 3 控件体系（`Microsoft.UI.Xaml.Controls.*`，如 `ToggleSwitch`、`ComboBox`、`Slider`、`ProgressBar`、`Expander` 等），消除技术栈偏离。
2. 单元测试环境中通过 `DesktopUiControlFactory.Describe(UiElementModel)` 提供强类型的 WinUI 3 组件描述符映射，使得 xUnit 测试可在无 XAML 激活上下文的纯 CLI 环境下 100% 验证类型映射与属性分支。
3. `EzWin.Desktop` 严禁直接链接插件 DLL 或绕过宿主读写内部状态，必须 100% 通过本机 Loopback `HTTP + SSE`（`http://127.0.0.1:8080/api/v3/*`）与 `EzWin.Host` 通信；当用户直接双击启动 `EzWin.Desktop` 且检测到后台宿主未运行时，由 `HostProcessSupervisor` 在后台自动拉起 `EzWin.Host` 并等待就绪。
