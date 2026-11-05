# EzWinCommand 插件驱动 Windows 自动化平台架构

## 1. 产品定位与核心目标

EzWinCommand 是一个**插件驱动的局域网 Windows 自动化与远端控制平台**。核心设计目标如下：

1. **轻量宿主，能力全插件化**：Windows 宿主（Core Host）只提供插件管理、状态与任务调度、工作流编排及通信基础设施；媒体播放、音频端点切换、显示器/OLED 护屏、应用启动与电竞模式等具体业务全部由独立插件实现。
2. **放文件即用（Drop-in Plugins）**：插件独立开发、打包与分发。将插件放入约定目录（或通过桌面端导入）即可自动发现、校验并加载，Windows 主程序无需重新编译。
3. **声明式双端动态界面**：插件通过结构化描述声明自身能力、状态、配置与控制界面。Windows 原生管理端与 Android 客户端根据描述动态渲染控制面板，新增或更新插件无需重新打包手机 App。
4. **跨插件自动化工作流**：不同插件暴露的原子能力可编排组合为多步自动化工作流（如一键进入/退出电竞模式）。

---

## 2. 已确立的整体架构基线

基于产品目标与 Windows / .NET / Expo 平台技术事实（见 `R-001` ~ `R-003`），以下底层技术架构直接确立为工程基线，不再作为开放选择题反复发散：

| 架构维度 | 确立方案 | 核心架构依据 |
|---|---|---|
| **Windows 宿主运行环境** | **.NET 8+ 用户交互会话常驻进程（User-Session Host）** | 随 Windows 登录自动启动，运行在当前交互桌面会话（`WinSta0`）。媒体会话（GSMTC）、Core Audio、显示器电源与 Raw Input、桌面应用启动均天然具备合法桌面上下文，无需引入 `Session 0` 系统服务与跨会话代理。 |
| **宿主与桌面 GUI 拓扑** | **Core Host 常驻（含轻量系统托盘）+ 桌面 GUI 按需独立进程** | `Core Host` 为无重型窗口的后台进程，持有系统托盘图标与全部后台服务；`Desktop GUI` 为独立进程。`EzWin.Desktop` 采用 WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式，通过关闭 VS 专属 MRT/MSIX 打包任务实现纯 CLI `dotnet build` 零错误编译），承载与移动端完全对称的 11 组件 `DeclarativeUiEngine`、四大管理 ViewModel 与单目录非打包启动，仅在用户打开管理窗口时按需启动，关闭窗口即退出进程，确保后台常驻零 UI 内存开销。 |
| **Windows 端发布形态** | **单目录非打包（Unpackaged）发布** | 免去个人/局域网场景下的 MSIX 自签名证书安装门槛，支持直接通过安装包或便携单目录部署启动。 |
| **插件运行与隔离模型** | **宿主进程内按插件 `AssemblyLoadContext`（ALC）加载** | 每个插件在独立 ALC 中通过 `AssemblyDependencyResolver` 解析自身依赖，兼顾第三方库版本隔离与进程内直接调用性能，保留 Win32/COM 线程亲和性。插件仅依赖极薄的 `EzWinCommand.PluginAbstractions` 契约库。 |
| **双端统一通信协议** | **单一 `HTTP + SSE` 控制面（Android 与桌面 GUI 共用）** | `Core Host` 内置统一 HTTP + SSE 服务。Android App（通过局域网 Bearer Device Key 鉴权）与本机桌面 GUI（通过 Loopback 免密/本机令牌）消费完全相同的能力、状态与动态 UI 契约；桌面端额外调用 `/admin/*` 接口管理插件生命周期与设备配对。 |
| **Android 客户端技术栈** | **React Native + Expo（Development Build / Prebuild）** | 采用 Expo Development Build 集成局域网 mDNS/NSD 发现与 Android Keystore 硬件加密存储等原生模块；内置通用声明式 UI 渲染引擎以实现新插件免重打包。 |
| **配对与局域网安全** | **单用户可信局域网 + 4 位配对码 + 每设备独立凭据** | 延续成熟的局域网安全模型：mDNS 发现 + Identity 核验，本机 GUI 展示 4 位临时配对码，配对成功后签发每设备独立的持久化 `Device Key`，支持单设备随时撤销与 SSE 实时断流。 |
| **数据存储与历史兼容** | **`%LocalAppData%\EzWinCommand` 原子 JSON 存储 + 全新 v3 协议** | 采用带临时文件原子替换（Write-Replace）的结构化 JSON 存储身份、设备关系、插件配置与工作流，零外部数据库依赖。全面采用新协议，退役旧版浏览器 Web 页面，不保留旧 Python 配置或 v2 协议兼容层。 |

---

## 3. 四大模块职责边界

```text
+-------------------------------------------------------------------------+
|                        Windows 用户交互会话 (WinSta0)                     |
|                                                                         |
|  +-------------------------------------------------------------------+  |
|  |                     Core Host (常驻后台进程 + 托盘)                  |  |
|  |  - 插件加载器 (ALC) & 生命周期管理     - 权威状态中心 & SSE 广播总线   |  |
|  |  - 统一命令路由 & 执行完成返回         - 跨插件命令调用总线           |  |
|  |  - 设备配对、鉴权 & mDNS 局域网广播    - HTTP + SSE 统一服务端        |  |
|  +-------------------------------------------------------------------+  |
|        ^                     ^                           ^              |
|        | 进程内契约           | Loopback HTTP+SSE         | LAN HTTP+SSE |
|        v                     v                           |              |
|  +-------------------------+   +--------------------+      |              |
|  |  .NET 插件包             |   | EzWin.Desktop 管理端 |     |              |
|  | - MediaPlayback         |   | (按需启动独立进程)   |      |              |
|  | - AudioDevice           |   | - 插件安装/启停/配置 |      |              |
|  | - OledScreenSaver       |   | - 配对码与设备管理   |      |              |
|  | - ApplicationLauncher   |   | - 桌面端插件控制面板 |      |              |
|  | - EsportsMode           |   +--------------------+      |              |
|  +-------------------------+                               |              |
+----------------------------------------------------------|--------------+
                                                           v
                                            +-----------------------------+
                                            |   Android App (Expo RN)     |
                                            | - 局域网发现、配对与会话恢复  |
                                            | - 声明式动态 UI 渲染与状态绑定 |
                                            +-----------------------------+
```

### 3.1 `.NET 插件`：原子能力与声明的提供者
- 封装具体 Windows API（Core Audio、GSMTC、Win32 显示器电源与 Raw Input、进程与 URI 启动），在插件内部管理所需的专用线程（如 COM STA/MTA 或窗口消息循环）。
- 通过清单与代码契约向宿主声明：能力动作（Actions）、参数与配置结构（JSON Schema）、实时可读状态（State）、二进制资源（如封面/图标）以及界面呈现描述。

### 3.2 `Core Host`：轻量运行与编排内核
- 扫描并校验 `plugins/` 目录，管理插件加载、启用、禁用、配置持久化与卸载。
- 维护全局可用能力目录与单调递增的状态修订号（Revision），将各插件主动推送的状态变更统一汇聚为客户端可订阅的单条 SSE 事件流。
- 统一调度插件命令执行直至完成并返回结果，提供跨插件调用总线（`InvokeCommandAsync`），统一处理服务端超时、防并发重入与结构化错误归属。

### 3.3 `桌面管理端（EzWin.Desktop）`：本机管理与控制中心
- `EzWin.Desktop` 采用 WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式，承载与移动端完全对称的 11 组件 `DeclarativeUiEngine`、四大管理 ViewModel 与单目录非打包启动）：
- 管理系统级功能：查看配对码、审批/撤销手机设备、管理开机自启与防火墙规则、查看宿主与插件诊断日志。
- 管理插件与工作流：导入/启用/禁用/卸载插件，基于插件的 JSON Schema 自动生成插件配置表单，创建或编辑自动化工作流。
- 直接复用声明式控件面板在桌面端操控所有已启用插件。

### 3.4 `React Native + Expo App`：随身动态控制端
- 负责局域网设备发现、配对建连、凭据安全存储及前后台断线快速恢复（Snapshot + Revision 增量同步）。
- 使用内置的标准语义组件库与 JSON Schema 表单引擎动态渲染各插件的控制卡片与工作流入口。

---

## 4. 核心设计议题（按服务端到客户端依赖顺序推进）

底层基础架构确立后，决定平台开发体验与核心机制的问题收敛为以下 4 个设计工单（详见 [Wayfinder 决策地图](planning/plugin-platform/map.md)）：

1. **[D-001：服务端与插件的交互契约（Host ↔ Plugin Contract）](planning/plugin-platform/tickets/D-001-host-plugin-contract.md)（已确立）**
   - 插件向服务端提供 4 要素（清单、`PluginDescriptor`、生命周期钩子、统一 `ExecuteAsync`）；所有命令统一为等待执行完毕后返回最终结果；状态采用插件主动 `PublishState` + 服务端快照缓存与单条 SSE 广播；服务端提供 `InvokeCommandAsync` 支持跨插件调用。
2. **[D-002：插件包规范与服务端的动态生命周期管理](planning/plugin-platform/tickets/D-002-plugin-package-and-lifecycle.md)（已确立）**
   - 采用 `plugins/<id>/` 目录包（含 `plugin.json`）与 `.ezplugin` 压缩包双安装入口；新装与启停运行期零重启实时生效，更新与卸载已加载插件通过 `.staging` / `.pending-delete` 配合 `Core Host` 后台秒级自重启完成。
3. **[D-003：声明式动态 UI 协议与通用组件模型](planning/plugin-platform/tickets/D-003-declarative-ui-protocol.md)（已确立）**
   - 采用“3 种轻量布局容器（`Section` / `Row` / `Column`）+ 3 种展示组件（`Text` / `Image` / `Progress`）+ 5 种交互传参组件（`Button` / `Input` / `Switch` / `Select` / `Slider`）”作为 v1 通用组件库；`Input` 支持单框直发与多控件组合传参；重度本机配置归桌面端，少量关键配置直接通过卡片组件在手机端承载。
4. **[D-004：首批插件拆包与业务边界](planning/plugin-platform/tickets/D-004-first-batch-plugins.md)（已确立）**
   - 拆分为 4 个基础插件（`ezwin.media-playback`、`ezwin.audio-device`、`ezwin.oled-screen-saver`、`ezwin.application-launcher`）与 1 个复合插件（`ezwin.esports-mode`，通过 `InvokeCommandAsync` 组合调用音频与应用启动插件）。

---

## 5. Monorepo 工程目录与代码结构规范

仓库采用顶层职责分层的 Monorepo 结构，将平台底座（`src/`）、独立插件（`plugins/`）、移动端工程（`mobile/`）与测试（`tests/`）明确隔离：

```text
EzWinCommand/
├── Directory.Build.props              # .NET 全局配置（TargetFramework、Nullable、插件自动投递规则）
├── Directory.Packages.props           # .NET 集中式 NuGet 包版本管理（CPM）
├── EzWinCommand.sln                   # Windows 端与官方插件统一解决方案
│
├── src/                               # 【核心平台底座】
│   ├── EzWin.PluginAbstractions/      # [纯契约库] 插件唯一依赖的极薄 SDK
│   ├── EzWin.Protocol/                # [共享模型] HTTP + SSE v3 传输 DTO（供 Host 与 Desktop 共享）
│   ├── EzWin.Host/                    # [服务端内核] 常驻后台进程 + 托盘 + ALC 加载器 + HTTP/SSE 服务
│   └── EzWin.Desktop/                 # [桌面管理端] 独立进程（WinUI 3 非打包桌面宿主 + 通用声明式 UI 渲染器）
│
├── plugins/                           # 【独立插件源码】（仅依赖 EzWin.PluginAbstractions，相互零引用）
│   ├── EzWin.Plugin.MediaPlayback/        # 媒体播放控制 (ezwin.media-playback)
│   ├── EzWin.Plugin.AudioDevice/          # 音量与音频设备 (ezwin.audio-device)
│   ├── EzWin.Plugin.OledScreenSaver/      # OLED 循环护屏 (ezwin.oled-screen-saver)
│   ├── EzWin.Plugin.ApplicationLauncher/  # 应用启动与进程控制 (ezwin.application-launcher)
│   └── EzWin.Plugin.EsportsMode/          # 电竞模式复合插件 (ezwin.esports-mode)
│
├── mobile/                            # 【Android 移动端】（React Native + Expo Development Build）
│   ├── app.json
│   ├── package.json
│   └── src/
│       ├── api/                       # HTTP + SSE 客户端与断线恢复状态机
│       ├── discovery/                 # mDNS 局域网发现与 Identity 校验
│       ├── storage/                   # Keystore 设备凭据安全存储
│       ├── renderer/                  # 11 个通用声明式 UI 组件渲染引擎
│       └── screens/                   # 连接/配对页、主遥控面板页、设备管理页
│
├── tests/                             # 【.NET 自动化测试】
│   ├── EzWin.Host.Tests/              # 宿主内核测试（生命周期、状态修订流、命令路由与鉴权）
│   └── EzWin.Plugins.Tests/           # 插件单元与契约合规性测试
│
├── artifacts/                         # 【本地构建产物与开发运行目录】（Git 忽略）
│   └── dev-plugins/                   # 编译 plugins/* 时自动按 plugins/<id>/ 结构投递到此目录供 Host 联调
│
└── docs/                              # 【架构、功能清单与规划文档】
```

### 5.1 核心工程内部代码分层

1. **`src/EzWin.PluginAbstractions`（插件 SDK）**
   - `IPlugin.cs` / `IPluginHostContext.cs`：插件生命周期入口与宿主回调上下文。
   - `Descriptors/`：`PluginManifest`（对应 `plugin.json`）、`PluginDescriptor`、`CommandDescriptor`、`CommandResult`。
   - `Ui/`：11 个通用声明式 UI 组件的 C# 强类型模型（`SectionNode`, `RowNode`, `ColumnNode`, `TextNode`, `ImageNode`, `ProgressNode`, `ButtonNode`, `InputNode`, `SwitchNode`, `SelectNode`, `SliderNode`），使插件用强类型代码即可构建 `UiDescriptor`，无需手写裸 JSON 字符串。
2. **`src/EzWin.Host`（服务端内核）**
   - `Hosting/`：单实例互斥锁、开机自启管理、轻量 Win32 系统托盘（按需拉起 `EzWin.Desktop.exe` 及退出平台）。
   - `Plugins/`：`PluginPackageScanner`（目录扫描与 `.staging`/`.pending-delete` 处理）、`PluginLoadContext`（自定义 `AssemblyLoadContext`）、`PluginManager`（插件启停状态机与 `InvokeCommandAsync` 跨插件调用路由）。
   - `State/`：`StateHub`（全量状态快照缓存、单调递增 `revision`、内容寻址二进制资源池、单条 SSE 多路复用广播）。
   - `Execution/`：`CommandDispatcher`（JSON Schema 参数校验、防重控制、服务端独立超时 `CancellationToken`）。
   - `Security/` & `Discovery/`：Server Identity、4 位配对码状态机、每设备独立凭据存储与局域网 mDNS 广播。
   - `Api/`：Kestrel HTTP + SSE 路由（公开控制端点 `/api/v3/*` 与本机 Loopback 专属管理端点 `/api/v3/admin/*`）。
3. **`src/EzWin.Desktop`（桌面管理端）**
   - 架构说明：`EzWin.Desktop` 采用 WinUI 3（`Microsoft.WindowsAppSDK` 非打包自包含模式，通过关闭 VS 专属 MRT/MSIX 打包任务实现纯 CLI `dotnet build` 零错误编译），承载与移动端完全对称的 11 组件 `DeclarativeUiEngine`、四大管理 ViewModel 与单目录非打包启动，确保代码与架构规范完全对齐。
   - `Clients/`：对接本机 `127.0.0.1` 的 HTTP + SSE 客户端。
   - `Renderer/`：纯代码实现的 11 个通用声明式 UI 组件渲染器（与移动端完全对称）。
   - `ViewModels/` & `Views/`：插件控制面板页、插件管理与配置页、设备配对管理页、宿主系统设置页及对应四大管理 ViewModel。
   - `Hosting/`：`HostProcessSupervisor` 负责按需透明拉起后台 `EzWin.Host`，保障关闭管理窗口即释放全部 UI 内存。
4. **开发期零拷贝联调机制（MSBuild 自动投递）**
   - 通过根目录 `Directory.Build.props` 统一定义构建后目标：`plugins/` 下各插件项目编译完成后，自动将 `plugin.json`、主程序集、`.deps.json` 及 `assets/` 同步至 `artifacts/dev-plugins/<plugin-id>/`；`EzWin.Host` 开发环境直接挂载该目录，实现改完代码按 F5 即可按真实独立插件包结构运行。

### 5.2 正式发行版安装结构与桌面运行体验

正式发行版安装到用户电脑后，遵循 **“程序二进制”、“插件包目录”与“用户配置/状态数据”三者分离** 的原则（同时支持标准安装与单目录绿色便携模式）：

```text
EzWinCommand/                              # 发行版根目录
├── EzWinCommand.exe                       # 桌面快捷方式与开始菜单入口（按需启动 GUI，若后台未运行则自动拉起 Host）
├── host/                                  # [后台内核] EzWin.Host.exe + EzWin.PluginAbstractions.dll
├── desktop/                               # [桌面界面] EzWin.Desktop.exe (WinUI 3 桌面管理宿主)
│
├── plugins/                               # [插件目录] 预置 5 个官方插件；用户拖入新插件文件夹或导入 .ezplugin 均落于此
│   ├── ezwin.media-playback/              #   ├── plugin.json
│   ├── ezwin.audio-device/                #   ├── EzWin.Plugin.*.dll
│   ├── ezwin.oled-screen-saver/           #   └── assets/
│   ├── ezwin.application-launcher/
│   └── ezwin.esports-mode/
│
└── data/                                  # [用户数据目录] 标准安装下位于 %LocalAppData%\EzWinCommand，便携模式下位于本目录
    ├── config/                            # 插件与宿主配置（与 plugins/ 代码目录分离，更新插件绝不丢失用户配置）
    │   ├── host.json                      # 端口、开机自启开关、插件启用/禁用状态表
    │   ├── ezwin.esports-mode.json        # 电竞模式配置（YY 房间号、目标音频设备等）
    │   └── ezwin.application-launcher.json# 应用启动白名单配置
    ├── state/                             # 核心安全与持久状态（原子写替换）
    │   ├── server_identity.json           # 服务端唯一 UUID 与显示名称
    │   └── paired_devices.json            # 已配对手机列表与独立 Device Key 密文/哈希
    └── logs/                              # 滚动诊断日志
        └── host.log
```

**桌面端无感双进程体验**：
- **开机自启**：Windows 登录时静默启动 `host/EzWin.Host.exe`（仅显示系统托盘图标，不弹窗）。
- **打开软件（桌面图标 / 托盘双击）**：启动 `EzWin.Desktop.exe`；若检测到后台 `EzWin.Host.exe` 未运行，自动先在后台拉起 `Host` 再呈现管理界面，用户无需感知两个 `.exe` 的存在。
- **关闭窗口（右上角 `×`）**：直接结束 `EzWin.Desktop.exe` 进程，彻底释放 UI 内存，后台 `Host` 与手机控制继续运行。
- **彻底退出（托盘右键“退出”）**：`Host` 通知打开的 `Desktop` 窗口关闭，调用全部插件 `StopAsync()` 释放系统资源后退出后台进程。

---

## 6. 分阶段建设路线

整体架构与 4 项核心设计机制已全部确立，工程按以下阶段推进实施：

1. **阶段一：服务端内核与插件 SDK 底座**
   - 落地 `EzWinCommand.PluginAbstractions` 契约库与 `Core Host`（ALC 插件加载器、状态缓存与单条 SSE 广播总线、统一命令调度与跨插件调用总线、配对与局域网发现、系统托盘）。
2. **阶段二：首批五大插件实现**
   - 落地 `EzWin.Plugin.AudioDevice`、`EzWin.Plugin.MediaPlayback`、`EzWin.Plugin.OledScreenSaver`、`EzWin.Plugin.ApplicationLauncher` 四个基础插件与 `EzWin.Plugin.EsportsMode` 复合插件。
3. **阶段三：EzWin.Desktop 桌面管理端**
   - 基于纯代码声明式桌面宿主落地本机设备配对管理、插件生命周期管理、本机插件配置页及基于 11 个通用组件的桌面控制面。
4. **阶段四：React Native + Expo 移动端**
   - 实现局域网发现与配对、连接状态机、通用声明式组件渲染器，完成端到端联调与真机验收。
5. **二期演进：通用工作流引擎**
   - 基于服务端已有的跨插件命令调用总线（`InvokeCommandAsync`），提供可视化/声明式工作流编排器。
