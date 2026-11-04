# 02 — 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管

**要实现的行为：** 插件主动调用 `PublishState` 或 `RegisterResource` 后，服务端在内存中聚合全量状态快照并递增全局 `revision`；客户端可通过 `GET /api/v3/state` 拉取最新快照、通过 `GET /api/v3/resources/{hash}` 获取封面/图标二进制流，并通过单条 `GET /api/v3/events` SSE 连接实时接收状态增量变更与插件目录刷新通知。

**前置依赖：** 01 — 插件契约与宿主最小加载及命令执行闭环

**状态：** ready-for-agent

- [ ] 插件调用 `PublishState` 时，服务端更新内存中的插件状态快照，分配单调递增的全局 `revision`，无需轮询插件。
- [ ] `GET /api/v3/state` 立即返回服务端内存中缓存的全局状态快照与当前 `revision`。
- [ ] `GET /api/v3/events` 提供单条多路复用 SSE 事件流，实时推送状态增量更新事件（含 `revision`、`pluginId`、`state`）与插件目录刷新事件，并支持心跳保活。
- [ ] 插件调用 `RegisterResource` 注册二进制数据后返回内容 SHA-256 哈希 ID，客户端可通过 `GET /api/v3/resources/{hash}` 下载对应资源并获得强缓存响应头。
- [ ] 通过 HTTP + SSE 协议入口的自动化测试验证快照拉取、SSE 实时增量推送及内容寻址资源下载。
