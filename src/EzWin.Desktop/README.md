# EzWin.Desktop

EzWinCommand 桌面管理端。

## 架构定位与设计考量

- **纯 CLI .NET 8 SDK 纯代码声明式桌面宿主**：
  由于开发与构建环境采用纯 CLI .NET 8 SDK（无完整 Visual Studio XamlCompiler / Windows App SDK 专属工作负载），`EzWin.Desktop` 采用纯代码声明式桌面宿主（承载与移动端完全对称的 11 组件 `DeclarativeUiEngine`、四大管理 ViewModel 与单目录非打包启动），确保代码与架构文档表述完全一致。
- **按需独立进程与零常驻 UI 内存**：
  与后台 `EzWin.Host` 常驻进程分离。用户双击打开管理窗口时启动，关闭窗口右上角 `×` 即完全退出进程并释放全部 UI 内存；当后台宿主尚未启动时，由 `HostProcessSupervisor` 自动在后台静默拉起 `EzWin.Host`。
- **与移动端 100% 对称的 11 声明式组件渲染引擎**：
  在 `DeclarativeUiEngine` 中原生实现 3 种容器（`Section`, `Row`, `Column`）、3 种展示（`Text`, `Image`, `Progress`）、5 种交互组件（`Button`, `Input`, `Switch`, `Select`, `Slider`），直接消费各插件的 `UiDescriptor`，插件无需为桌面端和移动端维护两套 UI。
- **四大管理模块 ViewModel**：
  1. `ControlDashboardViewModel`：桌面插件控制卡片面板与状态实时响应。
  2. `PluginManagementViewModel`：插件包导入、启用/禁用、卸载、打开插件目录与配置编辑。
  3. `DevicePairingViewModel`：4 位配对码展示与已配对设备管理/撤销。
  4. `SystemSettingsViewModel`：开机自启动设置、局域网防火墙规则辅助与诊断日志。
