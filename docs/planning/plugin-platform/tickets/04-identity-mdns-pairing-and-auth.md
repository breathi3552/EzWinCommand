# 04 — 电脑身份、局域网 mDNS 广播、4 位码配对与每设备独立凭据鉴权

**要实现的行为：** 服务端维护持久化的 `server_id` 并广播局域网 mDNS 服务；客户端可发起配对请求，本机管理接口读取真实 4 位配对码，客户端提交配对码后签发每设备独立的持久化 `Device Key`（含防爆破锁定与过期清理）；受保护控制接口与 SSE 流强制校验远端 Bearer Token（本机回环免密），撤销某台设备时立即切断其活动 SSE 流。

**前置依赖：** 01 — 插件契约与宿主最小加载及命令执行闭环；02 — 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管

**状态：** ready-for-agent

- [ ] 持久化管理 `data/state/server_identity.json`，`GET /api/v3/identity` 返回 `serverId`、显示名与协议版本；局域网 mDNS 广播支持网卡过滤且失败可降级。
- [ ] 实现完整 4 位数字配对状态机：发起请求、仅限本机回环管理接口读取真实 4 位配对码、校验成功原子落盘 `data/state/paired_devices.json` 并签发每设备独立 `Device Key`、累计错误锁定与超时过期清理。
- [ ] 远端访问受保护接口（`/catalog`、`/state`、`/events`、`/commands`、`/resources`、`/devices`）强制校验 Bearer `Device Key`，本机回环（Loopback）请求享有本机免密与 `/api/v3/admin/*` 管理权限。
- [ ] 支持已配对设备列表查询、重命名与按 `deviceId` 独立撤销；撤销设备时立即中断该设备正在保持的 SSE 连接，不影响其他已连接设备。
- [ ] 通过自动化测试完整验证配对成功、错误锁定、过期拒绝、鉴权拦截及撤销断流行为。
