# 媒体状态使用 Snapshot 与 SSE 同步

- **状态：** Superseded / Generalized by [ADR-0005](0005-plugin-platform-v3-architecture.md)

EzWinCommand 以完整媒体快照作为一致性基线，并通过带单调修订号的 SSE 发布后续变化；断线客户端按修订号恢复，慢消费者以最新状态优先。固定周期轮询会在状态不变时持续触发 Windows 集成、重复读取封面和设备，并可能让迟到响应覆盖新状态；Snapshot 与 SSE 将刷新成本绑定到真实变化，同时保留明确的恢复路径。

## Consequences

本决策在 [ADR-0005](0005-plugin-platform-v3-architecture.md) 中扩展为全平台通用状态总线（`StateHub`）：不再为单个业务维护专属 SSE 端点，而是以全局 `GET /api/v3/state` 为完整快照基线、以 `GET /api/v3/events` 单条多路复用 SSE 流承载所有插件的 `state_changed`（含全局单调递增 `revision`）与宿主 `catalog_changed` 事件。
