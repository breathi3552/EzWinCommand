# 16 — [P0 需求对齐] 将 EzWin.Desktop 完整迁移至真实 WinUI 3（Microsoft.WindowsAppSDK 非打包模式）

- **类型：** Implementation Ticket (Spec Alignment — WinUI 3)
- **角色标签：** `status:completed`, `area:desktop-winui3`
- **状态：** done
- **依赖：** 09, 14, 15

## 1. 背景与根因

在双轴代码审查的需求符合度（Spec）轴中发现：
- 架构共识与原始规范（`S-001 §实现决策 1`、工单 `09`）明确规定 `EzWin.Desktop` 采用 **WinUI 3（`Microsoft.WindowsAppSDK` 非打包模式）**。
- 此前实施工单 `09` 时误判纯 CLI `.NET 8 SDK` 无法编译 `Microsoft.WindowsAppSDK`，退而使用了 `<UseWPF>true</UseWPF>`，并在工单 `15` 中通过改写文档来迁就偏离的实现。
- 经实测验证，在纯 CLI `.NET 8 SDK` 下只需配置 `<TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>`、`<RuntimeIdentifier>win-x64</RuntimeIdentifier>`、`<UseWinUI>true</UseWinUI>`、`<WindowsPackageType>None</WindowsPackageType>`、`<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>`、`<EnableMsixTooling>false</EnableMsixTooling>`、`<EnableCoreMrtTooling>false</EnableCoreMrtTooling>`、`<EnablePriGeneration>false</EnablePriGeneration>` 并引用 `Microsoft.WindowsAppSDK`（`1.6.240923002`），即可在 1.7 秒内零错误编译真实 **WinUI 3（`Microsoft.UI.Xaml` / `Microsoft.UI.Xaml.Controls`）** 桌面程序。

## 2. 规范与改造方案

1. **升级 `Directory.Packages.props` 与 `src/EzWin.Desktop/EzWin.Desktop.csproj` 至真实 WinUI 3**：
   - 在 `Directory.Packages.props` 中登记 `<PackageVersion Include="Microsoft.WindowsAppSDK" Version="1.6.240923002" />`。
   - 将 `src/EzWin.Desktop/EzWin.Desktop.csproj` 与 `tests/EzWin.Desktop.Tests/EzWin.Desktop.Tests.csproj` 的目标框架升级为 `net8.0-windows10.0.19041.0`，开启 `<UseWinUI>true</UseWinUI>`（移除 `<UseWPF>true</UseWPF>`），引用 `Microsoft.WindowsAppSDK`。
2. **迁移 `EzWin.Desktop` 视图与控件工厂至 `Microsoft.UI.Xaml`（WinUI 3）**：
   - `src/EzWin.Desktop/Renderer/Views/DesktopUiControlFactory.cs` 与 `DeclarativeUiEngine.cs`：将 11 个通用声明式 UI 组件映射至真实的 **WinUI 3 `Microsoft.UI.Xaml.Controls`** 控件（`Border`、`StackPanel`、`Grid`、`TextBlock`、`Image`、`ProgressBar`、`Button`、`TextBox`、`ToggleSwitch`、`ComboBox`、`Slider`、`Expander`），新增 `CreateWinUiElement(UiElementModel)` 并提供强类型 `DesktopUiControlDescriptor` 映射体系。
   - `src/EzWin.Desktop/Views/`（`MainWindow.cs`、`ControlDashboardView.cs`、`PluginManagementView.cs`、`DevicePairingView.cs`、`SystemSettingsView.cs`）与 `src/EzWin.Desktop/Program.cs`、`App.cs`：全部迁移至 `Microsoft.UI.Xaml`（`Microsoft.UI.Xaml.Window`、`Microsoft.UI.Xaml.Application`、`Microsoft.UI.Xaml.Controls.*`、`Microsoft.UI.Dispatching.DispatcherQueue`）。
3. **还原架构文档与规范至真实 WinUI 3 表述**：
   - 更新 `docs/architecture.md`、`docs/planning/plugin-platform/tickets/S-001-plugin-platform-spec.md`、`docs/planning/plugin-platform/tickets/09-windows-host-shell-and-winui-desktop.md` 与 `docs/adr/0006-cli-buildable-desktop-shell.md`，明确记录 `EzWin.Desktop` 采用 **WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式，通过关闭 VS 专属 MRT/MSIX 打包任务实现纯 CLI `dotnet build` 编译）**。

## 3. 验收标准（Acceptance Criteria）

- [x] `src/EzWin.Desktop/EzWin.Desktop.csproj` 移除 `UseWPF`，启用 `<UseWinUI>true</UseWinUI>` 并引用 `Microsoft.WindowsAppSDK`，所有视图与 `DesktopUiControlFactory` 均使用 `Microsoft.UI.Xaml.Controls`。
- [x] `tests/EzWin.Desktop.Tests` 全面通过，验证 `DesktopUiControlFactory` 与视图层在 WinUI 3 类型体系下正常工作。
- [x] 全解决方案 `dotnet build` 与 `dotnet test` 100% 绿灯通过。
- [x] `docs/architecture.md`、`S-001`、工单 `09` 与 `ADR-0006` 还原并对齐为真实的 WinUI 3 非打包技术栈说明。

## 4. 实施与验证证据

- `EzWin.Desktop` 及 `EzWin.Desktop.Tests` 均成功迁移至 `net8.0-windows10.0.19041.0` 与 `Microsoft.WindowsAppSDK 1.6.240923002`，成功使用原生 WinUI 3 控件（如 `ToggleSwitch`、`Expander` 等）。
- 全解决方案 `dotnet test` 214 项测试 100% 通过（`EzWin.Desktop.Tests` 32 项、`EzWin.Host.Tests` 75 项、`EzWin.Plugins.Tests` 107 项全部绿灯）。
- 架构文档 `architecture.md`、`S-001`、工单 `09`、`ADR-0006` 及 `EzWin.Desktop/README.md` 均已更新对齐为真实 WinUI 3。
