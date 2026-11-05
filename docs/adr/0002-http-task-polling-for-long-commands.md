# 长命令使用 HTTP Task 与轮询

- **状态：** Superseded by [ADR-0005](0005-plugin-platform-v3-architecture.md)

EzWinCommand 将不能在普通请求周期内可靠完成的命令建模为独立 HTTP Task：Server 受理后返回任务标识，Web 和 Android 轮询任务状态。同步长请求无法区分网络中断与后台执行结果，WebSocket 或 SSE 双向任务通道又会为少量长命令引入更重的连接生命周期；持久化 Task 在断线、页面重建和 Server 恢复之间提供了明确边界。

## Consequences

本决策已被 [ADR-0005](0005-plugin-platform-v3-architecture.md) 替代：v3 插件平台移除 `202 Accepted` 任务轮询分叉，统一为服务端等待插件命令完整执行完毕后直接返回 `CommandResult`，并将命令执行 `CancellationToken` 与 HTTP `RequestAborted` 解耦（仅绑定命令独立超时与宿主优雅停机）。
