# 13 — [P1] 已加载插件覆盖更新（Staging）与卸载（Pending-Delete）宿主秒级自重启闭环

- **类型：** Implementation Ticket (Code Review Remediation — P1)
- **角色标签：** `status:done`, `area:host-lifecycle`
- **状态：** done
- **依赖：** 03, 09, 12

## 1. 背景与问题定义

需求符合度审查（Spec #1）指出：
- 根据 `S-001 §实现决策 4` 与 `D-002 §2`，当对**已加载**插件执行覆盖更新（写入 `.staging/<plugin-id>`）或卸载（写入 `.pending-delete`）时，宿主除了标记 `RestartRequired = true` 外，还应当触发后台宿主进程的秒级自重启，使启动前置的 `ApplyPendingDeleteAndStaging()` 立即生效，避免用户手动去任务管理器重启后台进程。
- 目前 `PluginManager.ImportPluginPackageAsync` 与 `UninstallPluginAsync` 仅返回 `RestartRequired = true`，未触发自重启协调器。

## 2. 规范与设计方案

1. **宿主重启协调器（`IHostRestartCoordinator`）**：
   - 在 `src/EzWin.Host/Hosting/IHostRestartCoordinator.cs` 与 `HostRestartCoordinator.cs` 中定义并实现宿主自重启协调服务：
     - 提供 `ScheduleRestart(string reason, TimeSpan? delay = null)` 方法与只读状态 `IsRestartScheduled` / `LastRestartReason`。
     - 当启用自动重启进程生成（生产环境默认开启，集成测试环境可通过配置或替身拦截进程派生）时，在短暂延迟（如 300ms，确保当前 HTTP 响应先完整返回给客户端）后启动新进程实例并调用 `IHostApplicationLifetime.StopApplication()` 优雅停机释放单实例 Mutex 与文件锁。
2. **管理 API 与 `PluginManager` 联动**：
   - 当 `POST /api/v3/admin/plugins/import` 或 `DELETE /api/v3/admin/plugins/{pluginId}` 返回 `RestartRequired == true` 时，自动调用 `IHostRestartCoordinator.ScheduleRestart(...)`。
   - 新增 `POST /api/v3/admin/system/restart` 端点，支持桌面管理端按需显式触发后台宿主重启。
3. **桌面管理端 `PluginManagementViewModel` 闭环**：
   - 当导入更新或卸载插件收到 `RestartRequired == true` 时，桌面端 `PluginManagementViewModel` 自动等待宿主重启就绪（或调用 `HostProcessSupervisor.EnsureHostRunningAsync`）并自动刷新插件列表。

## 3. 验收标准（Acceptance Criteria）

- [x] 已加载插件导入新版 `.ezplugin` 写入 `.staging` 时，除返回 `RestartRequired = true` 外，自动触发 `IHostRestartCoordinator.ScheduleRestart`。
- [x] 已加载插件执行卸载写入 `.pending-delete` 时，自动触发 `IHostRestartCoordinator.ScheduleRestart`。
- [x] 提供 `POST /api/v3/admin/system/restart` 接口并有集成测试覆盖。
- [x] 桌面端 `PluginManagementViewModel` 在覆盖更新或卸载返回 `RestartRequired = true` 时能自动等待宿主恢复并刷新列表。

## 4. 交付物与验证证据

1. **核心组件**：
   - `src/EzWin.Host/Hosting/IHostRestartCoordinator.cs` 与 `HostRestartCoordinator.cs`：实现宿主秒级自重启协调器，支持调度状态追踪、配置化派生控制以及在 `WebApplicationFactory` 测试环境下安全抑制进程派生与停机。
   - `src/EzWin.Host/Plugins/PluginManager.cs`：在 `ImportPluginPackageAsync`（已加载插件 Staging 更新）与 `UninstallPluginAsync`（已加载插件 Pending-Delete 卸载）返回 `RestartRequired = true` 时自动调度重启。
   - `src/EzWin.Host/Api/ApiEndpoints.cs`：暴露 `POST /api/v3/admin/system/restart` 与 `GET /api/v3/admin/system/restart`，并兼容 `DELETE /api/v3/admin/plugins/{pluginId}`。
   - `src/EzWin.Protocol/SystemDto.cs`：新增 `HostRestartRequest`、`HostRestartResponse` 与 `HostRestartStatusResponse` DTO。
   - `src/EzWin.Desktop/Clients/EzWinHostClient.cs`：增加 `RestartHostAsync` 与 `GetRestartStatusAsync`。
   - `src/EzWin.Desktop/ViewModels/PluginManagementViewModel.cs`：支持注入可选的宿主恢复等待委托（或通过 `HostProcessSupervisor`），在覆盖更新或卸载收到 `RestartRequired = true` 时自动等待宿主重启恢复并重新调用 `RefreshAsync` 刷新插件列表。
2. **测试覆盖**：
   - `tests/EzWin.Host.Tests/HostingTests/HostRestartCoordinatorTests.cs`：验证协调器调度状态记录、多重触发、安全拦截与停机回调。
   - `tests/EzWin.Host.Tests/HostingTests/SystemRestartEndpointTests.cs`：验证重启 API 请求与状态查询。
   - `tests/EzWin.Host.Tests/PluginRestartLifecycleTests.cs`：验证新插件导入不触发重启、覆盖更新 Staging 自动触发重启、已加载插件卸载自动触发重启。
   - `tests/EzWin.Desktop.Tests/DesktopViewModelsTests.cs`：验证桌面端 ViewModel 在收到 `RestartRequired = true` 时自动执行宿主恢复等待并刷新列表。
   - 全套测试（206 个测试用例）全部通过。
