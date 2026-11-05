# 23 — 桌面端“设备配对”视图补完（本机局域网连接地址展示、SSE 实时弹出 4 位配对码与倒计时）

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户在桌面端打开“设备配对”页面时，直观看到本机主机名与局域网可连接地址列表（如 http://192.168.x.x:8080）；当手机端发起配对请求时，桌面端通过 SSE pairing.code_generated 事件立即弹出高亮 4 位配对码与每秒递减的剩余有效时间倒计时，配对成功或设备撤销时自动刷新已配对设备列表。

**前置依赖：** 18 — EzWin.Host 真实 Kestrel 端口绑定与局域网身份暴露, 22 — 桌面端全局 SSE 实时事件流接入

**状态：** ready-for-agent

- [ ] `DevicePairingViewModel` 在初始化时调用 `GetIdentityAsync()` 获取主机名、监听端口与局域网 IP 列表，拼装出完整的 `LanConnectionUrls`（如 `http://192.168.1.x:8080`）并在 `DevicePairingView` 顶部卡片展示。
- [ ] `MainWindowViewModel` 的全局 SSE 循环将 `pairing.code_generated`、`pairing.succeeded`、`pairing.failed`、`pairing.locked`、`pairing.expired` 及 `device.paired`、`device.updated`、`device.revoked` 实时转发至 `DevicePairingViewModel`。
- [ ] `DevicePairingViewModel` 包含活跃配对码倒计时刷新逻辑，配对完成或过期后自动清理验证码并刷新设备列表，补齐单元测试。
