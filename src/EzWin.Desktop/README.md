# EzWin.Desktop

EzWinCommand 桌面管理端。

## 架构定位与设计考量

- **基于纯 CLI .NET 8 SDK 的 WinUI 3（Microsoft.WindowsAppSDK 非打包自包含模式）桌面宿主**：
  采用真实 **WinUI 3（`Microsoft.UI.Xaml`）** 技术栈，通过在项目配置中启用 `<UseWinUI>true</UseWinUI>`、`<WindowsPackageType>None</WindowsPackageType>`、`<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>` 并关闭 VS 专属的 MRT/MSIX 打包任务，实现在纯 CLI `.NET 8 SDK` 下秒级零错误编译，彻底消除技术栈偏离。
- **按需独立进程与零常驻 UI 内存**：
  与后台 `EzWin.Host` 常驻进程分离。用户双击打开管理窗口时启动，关闭窗口右上角 `×` 即完全退出进程并释放全部 UI 内存；当后台宿主尚未启动时，由 `HostProcessSupervisor` 自动在后台静默拉起 `EzWin.Host`。
- **与移动端 100% 对称的 11 声明式组件 WinUI 3 渲染引擎**：
  在 `DeclarativeUiEngine` 与 `DesktopUiControlFactory` 中将 3 种容器（`Section`, `Row`, `Column`）、3 种展示（`Text`, `Image`, `Progress`）、5 种交互组件（`Button`, `Input`, `Switch`, `Select`, `Slider`）原生映射为 WinUI 3 原生控件（如 `ToggleSwitch`、`ComboBox`、`Slider`、`ProgressBar`、`Expander` 等），直接消费各插件的 `UiDescriptor`，插件无需为桌面端和移动端维护两套 UI。
- **双模组件映射与单元测试保障**：
  `DesktopUiControlFactory` 提供强类型的 `DesktopUiControlDescriptor` 映射，既保障在无 XAML 激活上下文的纯 CLI xUnit 测试中 100% 验证控件体系，又在真实桌面运行期构造完整的 WinUI 3 交互控件树。
- **四大管理模块 ViewModel**：
  1. `ControlDashboardViewModel`：桌面插件控制卡片面板与状态实时响应。
  2. `PluginManagementViewModel`：插件包导入、启用/禁用、卸载、打开插件目录与配置编辑。
  3. `DevicePairingViewModel`：4 位配对码展示与已配对设备管理/撤销。
  4. `SystemSettingsViewModel`：开机自启动设置、局域网防火墙规则辅助与诊断日志。
