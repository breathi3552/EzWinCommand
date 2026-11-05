# 领域上下文索引

本项目采用多上下文领域文档组织。当前处于架构讨论阶段，上下文边界尚未确定；尚未登记上下文词汇表或上下文内部 ADR 目录。

Windows 核心、桌面 GUI、Android App 是交付模块，不自动等同于独立业务上下文。

## 登记规则

确认一个上下文时，登记其名称、职责、词汇表路径和内部 ADR 目录，再创建有实际内容的文档。
跨上下文概念须明确拥有者与映射关系，避免重复定义同名术语。

跨上下文 ADR 放在 `docs/adr/`，在产生第一项正式决策时创建。
领域文档的读取与维护规则见 [领域文档配置](docs/agents/domain.md)。

## 跨上下文架构决策（Cross-Context ADRs）

跨上下文架构决策记录位于 `docs/adr/`，索引如下：

| ADR 编号 | 决策标题 | 状态 | 演进与替代关系 | 关联范围 |
|---|---|---|---|---|
| [ADR-0001](docs/adr/0001-per-device-credentials.md) | 为每个已配对设备签发独立凭据 | Accepted | 在 [ADR-0005](docs/adr/0005-plugin-platform-v3-architecture.md) v3 插件平台中延续 | 安全、设备认证与配对 |
| [ADR-0002](docs/adr/0002-http-task-polling-for-long-commands.md) | 长命令使用 HTTP Task 与轮询 | Superseded | 被 [ADR-0005](docs/adr/0005-plugin-platform-v3-architecture.md) 替代（统一直接等待返回） | HTTP API、命令执行模型 |
| [ADR-0003](docs/adr/0003-single-mta-thread-for-windows-media.md) | Windows 媒体集成由单一 MTA 线程持有 | Accepted | 在 [ADR-0005](docs/adr/0005-plugin-platform-v3-architecture.md) 中收归插件内部线程模型管理 | Windows 媒体集成、线程模型 |
| [ADR-0004](docs/adr/0004-snapshot-and-sse-media-sync.md) | 媒体状态使用 Snapshot 与 SSE 同步 | Superseded | 在 [ADR-0005](docs/adr/0005-plugin-platform-v3-architecture.md) 中泛化为全平台通用状态总线与单 SSE 事件流 | 状态同步、SSE 传输 |
| [ADR-0005](docs/adr/0005-plugin-platform-v3-architecture.md) | 采用插件驱动的 v3 平台架构、统一长等待命令模型与 11 通用声明式 UI 原语 | Accepted | 替代 ADR-0002，扩展 ADR-0001、ADR-0003、ADR-0004 | 插件系统、宿主微内核、声明式 UI |
| [ADR-0006](docs/adr/0006-cli-buildable-desktop-shell.md) | 桌面管理端采用纯 CLI SDK 可编译的 WinUI 3（Microsoft.WindowsAppSDK 非打包自包含模式）独立进程宿主 | Accepted | 确立桌面壳 WinUI 3 独立自包含进程与纯 CLI MSBuild 构建模型 | 桌面 GUI、WinUI 3 架构 |
