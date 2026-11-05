# 22 — 桌面端全局 SSE 实时事件流接入（断线自动重连、revision 快照补偿与跨页面实时分发）

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 桌面管理端连接后台宿主后自动建立长连接 SSE 事件流订阅（含断线自动重连与 revision 乱序快照补偿），将 state.changed 与 catalog.changed 实时分发至控制面板与插件管理页，实现系统音量、媒体曲目、OLED 倒计时与插件启停状态的毫秒级界面同步，无需手动点击刷新。

**前置依赖：** 20 — WinUI 3 桌面端进程启动加固与非阻塞秒开主窗口

**状态：** ready-for-agent

- [ ] `MainWindowViewModel` 在连接宿主成功后启动后台 SSE 事件流循环（调用 `IEzWinHostClient.StartEventStreamAsync`），支持通过 `Dispose` / 取消令牌优雅停止，并在连接断开时自动重连与补拉快照。
- [ ] 收到 `state.changed` 事件时校验 `revision` 单调性：若连续则直接调用 `Dashboard.OnStateUpdated(pluginId, state)`；若发现跳号则触发 `GetStateAsync()` 全量快照补偿。
- [ ] 收到 `catalog.changed` 事件时自动刷新 `Dashboard` 与 `Plugins` 列表，并编写通过模拟 SSE 事件流自动驱动 `MainWindowViewModel` 刷新的集成测试。
