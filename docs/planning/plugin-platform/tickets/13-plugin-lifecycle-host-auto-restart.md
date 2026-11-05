# 13 — [P1] 已加载插件覆盖更新（Staging）与卸载（Pending-Delete）宿主秒级自重启闭环

- **类型：** Implementation Ticket (Code Review Remediation — P1)
- **角色标签：** `status:ready`, `area:host-lifecycle`
- **状态：** ready-for-agent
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

- [ ] 已加载插件导入新版 `.ezplugin` 写入 `.staging` 时，除返回 `RestartRequired = true` 外，自动触发 `IHostRestartCoordinator.ScheduleRestart`。
- [ ] 已加载插件执行卸载写入 `.pending-delete` 时，自动触发 `IHostRestartCoordinator.ScheduleRestart`。
- [ ] 提供 `POST /api/v3/admin/system/restart` 接口并有集成测试覆盖。
- [ ] 桌面端 `PluginManagementViewModel` 在覆盖更新或卸载返回 `RestartRequired = true` 时能自动等待宿主恢复并刷新列表。
