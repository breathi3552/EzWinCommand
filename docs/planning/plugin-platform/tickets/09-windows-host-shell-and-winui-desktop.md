# 09 — Windows 常驻后台宿主壳与 WinUI 3 桌面管理端

**要实现的行为：** 打通桌面端无感双进程体验：后台宿主支持开机登录静默自启与系统托盘常驻；双击桌面图标或托盘按需启动独立的 WinUI 3 桌面管理窗口（若后台未运行则自动拉起，关闭窗口即结束界面进程释放内存）；桌面端提供 4 位配对码展示与设备管理、插件导入/启停/卸载/打开插件目录与本机配置编辑，以及基于 11 个通用声明式组件的桌面控制面板。

**前置依赖：** 03 — 插件动态生命周期与本机配置持久化管理；04 — 电脑身份、局域网 mDNS 广播、4 位码配对与每设备独立凭据鉴权

**状态：** done

- [x] `EzWin.Host` 集成单实例互斥锁（`SingleInstanceGuard`）、系统托盘图标与菜单（`SystemTrayHost`，支持按需拉起 `EzWin.Desktop` 及退出平台优雅停机通知插件 `StopAsync`；托盘初始化异常安全降级）、登录自启注册（`StartupRegistrationService` 管理 HKCU Run 键并清理历史项，遵循 `SYS-11`，暴露 `/api/v3/admin/system/startup`）及局域网 TCP 与 mDNS UDP 5353 防火墙规则辅助配置（`FirewallRuleService` 遵循 `SYS-12` ~ `SYS-14`，识别权限提升要求，暴露 `/api/v3/admin/system/firewall`）。
- [x] 建立 `EzWin.Desktop` 桌面端工程：采用真实 WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式，通过关闭 VS 专属 MRT/MSIX 打包任务实现纯 CLI `dotnet build` 编译）；`HostProcessSupervisor` 启动时探测本机 `EzWin.Host`（`/api/v3/identity`），离线则后台静默拉起并轮询等待就绪；主窗口关闭时直接退出 `EzWin.Desktop` 进程释放全部 UI 内存，后台宿主继续常驻。
- [x] 实现桌面端四大核心视图与模型：`ControlDashboardViewModel`（搭载 11 个通用声明式组件渲染器 `DeclarativeUiEngine`）、`PluginManagementViewModel`（导入 `.ezplugin`、启停开关、卸载、一键打开物理 `plugins/` 目录、本机配置 JSON 编辑）、`DevicePairingViewModel`（实时显示 4 位配对码、已配对设备重命名与一键撤销并断连）、`SystemSettingsViewModel`（开机自启与防火墙入站规则管理）。
- [x] 编写桌面端组件渲染器（含 `$state` 路径解析、媒体卡组合、折叠区多 `Input/Select` 组合打包传参、`Slider` 100ms 节流与拖拽防跳变及失败回滚、`Button` 防重 loading 与二次确认）与客户端状态同步、后台拉起、端到端接口调用的完备自动化测试。

## 验收结论与测试证据
- 全解决方案 172 项自动化测试全部通过（`EzWin.Plugins.Tests` 99 项、`EzWin.Host.Tests` 52 项、`EzWin.Desktop.Tests` 21 项）。
- `SingleInstanceGuardTests`、`StartupRegistrationServiceTests`、`FirewallRuleServiceTests`、`SystemTrayHostTests`、`SystemEndpointsTests` 覆盖后台宿主壳与系统集成能力。
- `HostProcessSupervisorTests`、`DeclarativeUiEngineTests`、`DesktopViewModelsTests`、`DesktopHostIntegrationTests` 覆盖桌面端无感双进程拉起、11 个通用声明式 UI 交互树与真实 Host 回环端到端联调。
