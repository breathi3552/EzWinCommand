# 15 — [P3] 恢复架构决策记录（ADR 0001–0004）演进链并新增 v3 平台与桌面构建 ADR（0005–0006）

- **类型：** Implementation Ticket (Code Review Remediation — P3)
- **角色标签：** `status:ready`, `area:docs-and-adr`
- **状态：** ready-for-agent
- **依赖：** 09, 14

## 1. 背景与问题定义

双轴代码审查发现两项文档与架构记录可追溯性问题：
1. **旧版 ADR 被直接删除（Standards 审查违规 #2）**：
   - `docs/agents/domain.md` 明确规定：“推翻旧决策时新增 ADR，注明替代关系”。此前提交 `a738bc9` 物理删除了 `docs/adr/0001-per-device-credentials.md` ~ `0004-snapshot-and-sse-media-sync.md`，导致历史决策演进链断裂。
2. **桌面端技术栈在无 VS 纯 CLI 环境下的工程落地需同步至 `S-001`、工单 `09` 与 ADR（Spec 审查发现 #3）**：
   - `docs/architecture.md` 已更新说明桌面端在纯 CLI `.NET 8 SDK` 下采用代码式 `Microsoft.WindowsDesktop.App` 构建，但 `S-001`、`09-windows-host-shell-and-winui-desktop.md` 及 ADR 尚未统一记录这一工程演进决策。

## 2. 规范与设计方案

1. **恢复 `docs/adr/0001` ~ `0004` 并标注演进状态**：
   - 从 `9f39a16` 恢复 `docs/adr/0001-per-device-credentials.md`、`0002-http-task-polling-for-long-commands.md`、`0003-single-mta-thread-for-windows-media.md`、`0004-snapshot-and-sse-media-sync.md`。
   - `0001`（每设备独立凭据）与 `0004`（快照 + SSE 状态同步）标注为 `Accepted (Extended in ADR-0005 for v3 Plugin Platform)`。
   - `0002`（HTTP 202 任务轮询）标注为 `Superseded by ADR-0005`（v3 统一为服务端等待执行完毕直接返回 `CommandResult`，超时与 `RequestAborted` 解耦）。
   - `0003`（媒体单 MTA 线程）标注为 `Accepted (Scoped to ezwin.media-playback & ezwin.audio-device in ADR-0005)`。
2. **新增 `docs/adr/0005-plugin-platform-v3-architecture.md` 与 `docs/adr/0006-cli-buildable-desktop-shell.md`**：
   - `0005`：记录 v3 插件化平台、11 通用声明式 UI 组件与单条多路复用 SSE 对 `0001`~`0004` 的继承与替代关系。
   - `0006`：记录桌面管理端 `EzWin.Desktop` 采用纯 CLI `.NET 8 SDK` 可编译的代码式 `Microsoft.WindowsDesktop.App` 宿主替代依赖完整 VS `XamlCompiler.exe` 的方案，并同步更新 `S-001` 与 `09-windows-host-shell-and-winui-desktop.md` 中的表述。

## 3. 验收标准（Acceptance Criteria）

- [ ] `docs/adr/0001` ~ `0006` 完整存在，旧决策与新决策之间的 `Superseded by` / `Supersedes` 链接清晰完备，符合 `docs/agents/domain.md` 规范。
- [ ] `docs/architecture.md`、`S-001-plugin-platform-spec.md` 与 `09-windows-host-shell-and-winui-desktop.md` 对 `EzWin.Desktop` 的技术栈描述完全一致。
