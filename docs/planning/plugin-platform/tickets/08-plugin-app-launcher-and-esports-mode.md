# 08 — 应用启动与进程控制插件（ezwin.application-launcher）及电竞模式复合插件（ezwin.esports-mode）

**要实现的行为：** `ezwin.application-launcher` 支持按本机白名单配置启动程序、唤起 `yy://` / `steam://` 协议链接、等待目标进程出现及受控关闭进程；`ezwin.esports-mode` 通过服务端 `InvokeCommandAsync` 依次编排调用 `ezwin.audio-device` 与 `ezwin.application-launcher` 完成一键进入/退出电竞模式，并通过卡片底部的可折叠 `Section`（含 `Input` 与 `Select`）直接在遥控面板上支持修改 YY 房间号与目标音频设备。

**前置依赖：** 03 — 插件动态生命周期与本机配置持久化管理；05 — 音量与音频设备插件（ezwin.audio-device）

**状态：** ready-for-agent

- [ ] 实现 `EzWin.Plugin.ApplicationLauncher`（ID：`ezwin.application-launcher`）：支持白名单应用启动、URI 协议处理器校验与唤起、等待目标进程出现（带超时）、按名称受控终止目标进程。
- [ ] 实现 `EzWin.Plugin.EsportsMode`（ID：`ezwin.esports-mode`）：自身不直接调用底层音频或系统进程 API，完全通过 `hostContext.InvokeCommandAsync` 组合调用 `ezwin.audio-device` 与 `ezwin.application-launcher`。
- [ ] 进入电竞模式按顺序执行：切换目标耳机音频（三种默认角色）→ 校验并唤起 `yy://` 进房并等待进程 → 启动 Steam / CS2，任一步失败立即停止并报告失败阶段；退出电竞模式关闭 CS2 与 YY（保留 Steam）并切回退出目标音频设备。
- [ ] `ezwin.esports-mode` 的 `UiDescriptor` 包含进/退电竞按钮，以及底部可折叠 `Section`（内含修改 YY 房间号的 `Input` 和选择进/退目标音频设备的 `Select`）。
- [ ] 通过自动化测试验证两个插件的单体行为及通过服务端命令总线完成的跨插件电竞编排闭环。
