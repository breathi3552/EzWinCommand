---
id: D-004
type: Grilling
mode: HITL
status: done
labels: []
parent: ../map.md
---

# D-004：首批插件拆包与业务边界

## 前置依赖

- [D-001](D-001-host-plugin-contract.md)（已完成）
- [D-002](D-002-plugin-package-and-lifecycle.md)（已完成）
- [D-003](D-003-declarative-ui-protocol.md)（已完成）

## 核心问题

在服务端契约（`D-001`）、插件包生命周期（`D-002`）与通用 UI 组件体系（`D-003`）全部锁定、且通用工作流引擎延后至二期的前提下，首版要迁移的业务能力如何切分为具体的插件包，并采用无歧义的工整命名？

## 最终确立方案：4 个基础插件 + 1 个复合插件

| 插件唯一 ID | 程序集名称 | 显示名称 | 核心职责与实现边界 |
|---|---|---|---|
| `ezwin.media-playback` | `EzWin.Plugin.MediaPlayback` | 媒体播放控制 | 监听 Windows GSMTC 媒体会话，提供当前曲目、歌手、播放状态与专辑封面二进制资源，执行上一首 / 播放暂停 / 下一首控制。 |
| `ezwin.audio-device` | `EzWin.Plugin.AudioDevice` | 音量与音频设备 | 基于 Core Audio / PolicyConfig 控制系统主音量（0–100）、枚举活动输入/输出音频端点、切换默认输出/输入设备（支持指定角色）。 |
| `ezwin.oled-screen-saver` | `EzWin.Plugin.OledScreenSaver` | OLED 循环护屏 | 内聚 OLED 循环护屏状态机（5 秒初始倒计时浮窗 → `SC_MONITORPOWER` 全局关屏 → 监听亮屏事件开启 60 秒再保护倒计时 → 任意键盘按键或本机取消按钮终止循环）。 |
| `ezwin.application-launcher` | `EzWin.Plugin.ApplicationLauncher` | 应用启动与进程控制 | 提供通用的本机白名单应用启动（按路径与参数）、URI 协议唤起（如 `yy://`、`steam://`）、等待进程就绪以及受控关闭进程能力。 |
| `ezwin.esports-mode` | `EzWin.Plugin.EsportsMode` | 电竞模式 | 自身不编写底层音频或进程代码，通过服务端的 `hostContext.InvokeCommandAsync` 依次编排调用 `ezwin.audio-device` 与 `ezwin.application-launcher` 完成进退电竞流程；卡片底部通过可折叠 `Section`（含 `Input` 与 `Select`）承载房间号与目标设备配置。 |