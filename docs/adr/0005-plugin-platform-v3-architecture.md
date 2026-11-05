# 采用插件驱动的 v3 平台架构、统一长等待命令模型与 11 通用声明式 UI 原语

- **状态：** Accepted（Supersedes [ADR-0002](0002-http-task-polling-for-long-commands.md)，Extends [ADR-0001](0001-per-device-credentials.md)、[ADR-0003](0003-single-mta-thread-for-windows-media.md)、[ADR-0004](0004-snapshot-and-sse-media-sync.md)）

EzWinCommand v3 将服务端内核收敛为对具体业务零感知的通用插件宿主（`EzWin.Host`），所有自动化能力（媒体、音频、OLED 护屏、应用启动与电竞模式）均实现 `EzWin.PluginAbstractions` 契约并通过独立 `AssemblyLoadContext` 加载；命令执行统一采用服务端等待完成直接返回 `CommandResult` 的单一同步语义（`CancellationToken` 仅绑定命令自身超时与宿主停机，不绑定客户端 HTTP `RequestAborted`）；状态同步采用 `GET /api/v3/state` 全局快照与 `GET /api/v3/events` 单条多路复用 SSE 流；双端 UI 统一由 11 个通用声明式原语（3 个容器 `Section`/`Row`/`Column`、3 个展示组件 `Text`/`Image`/`Progress`、5 个交互组件 `Button`/`Input`/`Switch`/`Select`/`Slider`）动态组合渲染。相比旧版硬编码路由与 202 任务轮询双轨制，该设计消除了客户端轮询状态机复杂度与插件专属卡片耦合，使新增或更新插件无需重编宿主或发版移动端。

## Consequences

所有插件必须严格只依赖 `EzWin.PluginAbstractions`，复合插件（如 `ezwin.esports-mode`）必须通过 `IPluginHostContext.InvokeCommandAsync` 跨插件调度能力。插件代码目录（`plugins/<id>/`）与本机持久化配置（`%LocalAppData%\EzWinCommand\data\config\<id>.json`）物理分离；新插件导入与启停支持运行期零重启生效，已加载插件的覆盖更新与卸载通过 `.staging` / `.pending-delete` 配合 `IHostRestartCoordinator` 秒级自重启完成安全替换。
