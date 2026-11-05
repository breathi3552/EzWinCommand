---
id: WF-PLUGIN-PLATFORM
type: map
status: done
labels: [wayfinder:map]
---

# 插件驱动平台：Wayfinder 决策地图

## 终点

产出整个平台的可实施架构规格与分阶段建设路线，消除编码前的核心架构分歧。（已全部达成，详见 [架构蓝图](../../architecture.md)）

## 已确立的架构基线与决策

1. **运行会话与进程拓扑**：Windows 核心服务端（`Core Host`）随用户登录自动启动，常驻当前用户交互会话（`WinSta0`）并持有轻量系统托盘；桌面管理端（`WinUI 3 Desktop GUI`）作为独立进程按需启动，关闭窗口即退出进程。
2. **双端统一控制协议**：`Core Host` 提供统一的 `HTTP + SSE` 服务。Android App（局域网 Bearer Device Key 鉴权）与桌面 WinUI 3 GUI（Loopback 本地连接 + `/admin` 管理接口）消费完全相同的能力、状态与动态 UI 描述契约；旧版浏览器 Web 页面退役。
3. **.NET 插件加载模型**：插件在 `Core Host` 进程内通过按插件隔离的 `AssemblyLoadContext` + `AssemblyDependencyResolver` 加载，仅依赖极薄的 `EzWinCommand.PluginAbstractions` 契约库。
4. **客户端工程与构建路线**：Windows 采用 .NET 8+ 与 WinUI 3 非打包（Unpackaged）发布；Android 采用 React Native + Expo（Development Build / Prebuild）集成 mDNS 发现与 Keystore 安全存储，内置通用声明式控件渲染引擎。
5. **数据存储与分期边界**：本机状态、设备关系与插件配置采用 `%LocalAppData%\EzWinCommand` 下的结构化 JSON 原子写替换存储；启用全新 v3 协议；通用工作流引擎放入二期阶段。
6. **[D-001：服务端与插件的交互契约](tickets/D-001-host-plugin-contract.md)**：插件向服务端提供 4 要素（清单、`PluginDescriptor`、生命周期钩子、统一 `ExecuteAsync`）；所有命令统一为等待执行完毕后返回最终结果（服务端独立超时，不随客户端 HTTP 断连中断）；状态采用插件主动 `PublishState` + 服务端快照缓存与单条 SSE 广播；服务端提供 `InvokeCommandAsync` 支撑复合插件跨插件调用。
7. **[D-002：插件包规范与服务端的动态生命周期管理](tickets/D-002-plugin-package-and-lifecycle.md)**：采用目录包（`plugin.json` + 主程序集 + `assets/`）与 `.ezplugin` 压缩包双安装入口；新装插件与启用/禁用运行期零重启实时生效，更新与卸载已加载插件通过 `.staging` / `.pending-delete` 标记配合 `Core Host` 后台秒级自重启完成物理替换与资源回收。
8. **[D-003：声明式动态 UI 协议与通用组件模型](tickets/D-003-declarative-ui-protocol.md)**：采用“3 种轻量布局容器（`Section` / `Row` / `Column`）+ 3 种展示组件（`Text` / `Image` / `Progress`）+ 5 种交互传参组件（`Button` / `Input` / `Switch` / `Select` / `Slider`）”作为 v1 通用组件库；`Input` 支持单框直发与多控件组合传参；重度本机配置归桌面端，少量关键配置直接通过卡片组件在手机端承载。
9. **[D-004：首批插件拆包与业务边界](tickets/D-004-first-batch-plugins.md)**：首批拆分为 4 个基础插件（`ezwin.media-playback`、`ezwin.audio-device`、`ezwin.oled-screen-saver`、`ezwin.application-launcher`）与 1 个复合插件（`ezwin.esports-mode`，通过 `InvokeCommandAsync` 调用音频与应用启动插件）。

## 核心设计工单

| ID | 类型 | 核心议题 | 状态 | 前置依赖 |
|---|---|---|---|---|
| [D-001](tickets/D-001-host-plugin-contract.md) | Grilling / HITL | 服务端与插件的交互契约（Host ↔ Plugin Contract） | done | 无 |
| [D-002](tickets/D-002-plugin-package-and-lifecycle.md) | Grilling / HITL | 插件包规范与服务端的动态生命周期管理 | done | D-001 |
| [D-003](tickets/D-003-declarative-ui-protocol.md) | Grilling / HITL | 声明式动态 UI 协议与通用组件模型 | done | D-001, D-002 |
| [D-004](tickets/D-004-first-batch-plugins.md) | Grilling / HITL | 首批插件拆包与业务边界 | done | D-001, D-002, D-003 |
| [S-001](tickets/S-001-plugin-platform-spec.md) | Spec / AFK | 平台完整架构与实现规范（Spec） | done | D-001 ~ D-004 |

## 已完成的技术事实核验

- [R-001：Windows 会话、后台运行与 WinUI 3 限制](research/R-001-windows-session-runtime.md)
- [R-002：.NET 插件加载、卸载与隔离限制](research/R-002-dotnet-plugin-isolation.md)
- [R-003：JSON Schema 与 Expo 动态界面的实际边界](research/R-003-schema-expo-dynamic-ui.md)

## 实施工单（Tracer-Bullet Vertical Slices）

| 编号 | 工单 | 状态 | 前置依赖 |
|---|---|---|---|
| [01](tickets/01-plugin-contract-and-host-command-loop.md) | 插件契约与宿主最小加载及命令执行闭环 | done | 无 |
| [02](tickets/02-state-snapshot-sse-and-resources.md) | 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管 | done | 01 |
| [03](tickets/03-plugin-dynamic-lifecycle-and-config.md) | 插件动态生命周期与本机配置持久化管理 | done | 01, 02 |
| [04](tickets/04-identity-mdns-pairing-and-auth.md) | 电脑身份、局域网 mDNS 广播、4 位码配对与每设备独立凭据鉴权 | done | 01, 02 |
| [05](tickets/05-plugin-audio-device.md) | 音量与音频设备插件（`ezwin.audio-device`） | done | 01, 02 |
| [06](tickets/06-plugin-media-playback.md) | 媒体播放控制插件（`ezwin.media-playback`） | done | 01, 02 |
| [07](tickets/07-plugin-oled-screen-saver.md) | OLED 循环护屏插件（`ezwin.oled-screen-saver`） | done | 01, 02 |
| [08](tickets/08-plugin-app-launcher-and-esports-mode.md) | 应用启动插件（`ezwin.application-launcher`）与电竞模式插件（`ezwin.esports-mode`） | done | 03, 05 |
| [09](tickets/09-windows-host-shell-and-winui-desktop.md) | Windows 常驻后台宿主壳与 WinUI 3 桌面管理端 | done | 03, 04 |
| [10](tickets/10-mobile-expo-connection-and-pairing.md) | Android 客户端（Expo）：局域网发现、配对建连、安全存储与断线恢复 | done | 02, 04 |
| [11](tickets/11-mobile-expo-declarative-ui-renderer.md) | Android 客户端（Expo）：11 个通用声明式 UI 组件渲染引擎与全插件遥控面板 | done | 10 |

### 阶段五：终局代码审查（Code Review）问题分级收敛与加固

| 编号 | 切片名称 | 状态 | 依赖 |
|---|---|---|---|
| [12](tickets/12-security-whitelist-and-storage-unification.md) | [P0] 应用启动严格白名单收敛与宿主存储路径/原子写统一 | done | 03, 04, 08 |
| [13](tickets/13-plugin-lifecycle-host-auto-restart.md) | [P1] 已加载插件覆盖更新与卸载宿主秒级自重启闭环 | done | 03, 09, 12 |
| [14](tickets/14-desktop-declarative-ui-engine-modularization.md) | [P2] 桌面端声明式 UI 渲染引擎模块化拆分与多态重构 | done | 09, 13 |
| [15](tickets/15-adr-evolution-chain-and-spec-alignment.md) | [P3] 恢复 ADR 0001–0004 演进链并新增 ADR 0005–0006 | done | 09, 14 |
| [16](tickets/16-desktop-winui3-migration.md) | [P0 需求对齐] 将 EzWin.Desktop 完整迁移至真实 WinUI 3（Microsoft.WindowsAppSDK） | done | 09, 14, 15 |
| [17](tickets/17-v2-review-fixes-and-alignment.md) | 第二轮审查全量收敛：桌面 Input 补完、OLED 严格键盘退出、托盘路径与索引对齐 | done | 07, 09, 14, 15, 16 |

### 阶段六：运行期完成度补完与端到端实机打磨（S-002）

| 工单 | 标题 | 状态 | 依赖 |
| :--- | :--- | :--- | :--- |
| [18](tickets/18-host-port-binding-and-lan-identity.md) | EzWin.Host 真实 Kestrel 端口绑定（0.0.0.0:8080）与 /api/v3/identity 局域网 IP/端口真实暴露 | ready-for-agent | - |
| [19](tickets/19-bundled-official-plugins-and-dual-directory-scan.md) | 五大官方插件随包内置部署（bundled-plugins）与宿主双目录合并加载（剔除测试假插件） | ready-for-agent | 18 |
| [20](tickets/20-desktop-winui3-bootstrap-and-async-host-probe.md) | WinUI 3 桌面端进程启动加固（XamlCheckProcessRequirements、XamlControlsResources）与非阻塞秒开主窗口 | ready-for-agent | 18 |
| [21](tickets/21-desktop-ui-thread-creation-and-error-banner.md) | 移除桌面端静默吞异常代码（catch { VisualElement = null }）并实现命令执行错误提示横幅 | ready-for-agent | 20 |
| [22](tickets/22-desktop-global-sse-event-stream-wiring.md) | 桌面端全局 SSE 实时事件流接入（断线自动重连、revision 快照补偿与跨页面实时分发） | ready-for-agent | 20 |
| [23](tickets/23-desktop-device-pairing-view-realtime-and-lan-urls.md) | 桌面端“设备配对”视图补完（本机局域网连接地址展示、SSE 实时弹出 4 位配对码与倒计时） | ready-for-agent | 18, 22 |
| [24](tickets/24-desktop-renderer-semantic-icons-and-image-placeholder.md) | 桌面端声明式 UI 渲染器——Button 与 Image 语义化图标映射及 $state 动态图标切换 | ready-for-agent | 21 |
| [25](tickets/25-desktop-renderer-labeled-controls-and-card-layout.md) | 桌面端声明式 UI 渲染器——Slider、Select、Input、Progress 与 Section 完整标签、实时数值/单位与卡片排版 | ready-for-agent | 21 |
| [26](tickets/26-plugin-audio-device-e2e-polish.md) | ezwin.audio-device（音频设备插件）实机声卡枚举、静音开关、主音量滑块与输出/输入切换端到端校准 | ready-for-agent | 19, 25 |
| [27](tickets/27-plugin-media-playback-empty-state-and-artwork-e2e.md) | ezwin.media-playback（媒体播放插件）无媒体空状态优雅展示、专辑封面资源加载与动态播放/暂停按钮联动 | ready-for-agent | 19, 24 |
| [28](tickets/28-plugin-oled-screen-saver-window-and-progress-e2e.md) | ezwin.oled-screen-saver（OLED 护屏插件）本机置顶倒计时窗口与控制面板实时倒计时进度条同步 | ready-for-agent | 19, 25 |
| [29](tickets/29-plugin-launcher-esports-defaults-and-config-template.md) | ezwin.application-launcher 与 ezwin.esports-mode 开箱预置安全白名单及“插件管理”页默认配置模板生成 | ready-for-agent | 19, 21, 25 |
| [30](tickets/30-mobile-expo-bootstrap-and-official-plugins-alignment.md) | 移动端 Expo 启动入口（index.js、babel.config.js）补齐与五大官方插件 11 组件渲染端到端对齐 | ready-for-agent | 18, 26, 27, 28, 29 |
