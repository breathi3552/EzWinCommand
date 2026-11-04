# R-001：Windows 会话、后台运行与 WinUI 3 限制

- 调研日期：2026-11-03（UTC）。
- 对应工单：`../tickets/R-001-windows-session-runtime.md`。
- 项目基线：`docs/architecture.md`。C# / .NET 已确定；WinUI 3、核心与 GUI 独立进程 + IPC 均为建议方案，具体版本、身份和部署方式尚未决定。
- 方法：实际抓取、阅读 Microsoft Learn 正文及官方 API 定义；补充一篇 Microsoft Support 的锁屏说明。`web_access` 用于检索，其 fetch 接口报工具错误后，使用 Python 标准库 `urllib.request` 直接 HTTPS 抓取官方页面并提取正文。搜索摘要不作为已核实证据；未使用 Microsoft Q&A 回答作为结论依据。
- 执行边界：仅保存本研究文件；未创建实现或原型，未运行构建、测试、格式化或 linter，未读取凭据、仓库外备份。

本文用 **官方事实** 标识文档明示行为，用 **推论** 标识跨来源归纳，用 **建议** 标识供后续决策使用的设计输入。文中的来源编号均链接到实际查阅的一手页面，集中索引见第 7 节。

## 1. 结论摘要

1. **官方事实：Windows 服务不能直接与用户交互。** Microsoft 明确指出 Windows Vista 起服务不能直接与用户交互；服务运行在 Session 0，默认使用非交互窗口站。官方给出的间接交互方式包括 `WTSSendMessage`，或在交互用户上下文启动另一个 GUI 程序并通过 IPC 通信。**推论：系统级宿主不能仅靠 LocalSystem 身份，就把窗口、输入或应用启动自然投递到当前用户桌面。** [S01] [S02] [S03]
2. **官方事实：锁屏保留打开的应用，注销关闭应用。** 锁屏期间的安全桌面与普通应用桌面不同；后台进程存活不等于其桌面交互仍可用。**推论：锁屏本身不是普通桌面进程的退出边界，但“锁屏后每项插件能力继续成功”需要逐 API 核验。** [S04] [S05] [S06] [S07]
3. **官方事实：未登录、断开连接和多个会话各有独立含义。** 服务可按启动配置在开机后运行；未登录时不能假设已有目标用户应用桌面。断开连接不等于注销；不同会话各有自己的 `WinSta0`。物理控制台会话 ID 不表示全部登录用户，也不证明桌面已解锁。 [S02] [S03] [S08] [S09] [S10] [S11] [S29]
4. **官方事实：桌面 API 有具体上下文限制。** `LockWorkStation` 要求交互桌面和已登录用户；窗口消息/钩子受桌面边界约束；`SendInput` 受 UIPI 完整性级别限制；`QueryDisplayConfig` 无法访问控制台会话或在远程会话运行时可返回 `ERROR_ACCESS_DENIED`。**推论：不能把“调用 Win32 API”整体视为服务端可直接实现的能力。** [S03] [S05] [S12] [S13]
5. **官方事实：WinUI 3 是 Windows App SDK 提供的桌面 UI 框架，支持 C# / C++，支持打包和非打包部署。** 官方概述给出的技术基线为 Windows 10 1809 / build 17763 及以后；实际支持还取决于 SDK 版本和 OS 服务周期。部署必须分别处理包身份、Windows App SDK runtime、.NET、VC++ 依赖、架构与初始化。 [S14] [S15] [S16] [S17] [S18] [S19] [S20]
6. **结论边界：本调研不决定进程拓扑。** 已核实的是“交互桌面能力不能由 Session 0 服务直接承担”的平台边界；尚未找到足以覆盖所有 Windows App SDK 组件、服务账户和部署模式的统一服务宿主支持承诺，也未核实本项目每个音频/媒体/显示器 API 的无用户运行能力。相关未核实项见第 5 节。 [S01] [S16] [S17] [S19]

## 2. Windows 会话与后台生命周期

### 2.1 会话、窗口站、桌面不是同一层概念

**官方事实：**

- 窗口站是可保护对象，含剪贴板、atom table 和桌面对象；窗口站归属一个会话。只有交互窗口站能显示 UI、接收用户输入，名称为 `WinSta0`；每个远程桌面会话有自己的 `WinSta0`，并非整机只有一个。 [S02] [S08]
- 桌面承载窗口、菜单、钩子。窗口消息只能在同一桌面的进程之间发送；钩子只能接收同一桌面中窗口的相关消息。同一窗口站一次只有一个输入桌面处于活动状态。 [S03]
- Windows 锁定或登录时显示安全桌面；第三方软件在安全桌面运行受到额外限制。辅助技术有专门注册机制，该机制不是普通自动化插件的通用授权。 [S06]
- 服务运行在 Session 0；`SERVICE_INTERACTIVE_PROCESS` 等历史交互式服务技术不应进入新代码。官方还警告 LocalSystem 服务不要在交互桌面创建窗口，也不要靠相关窗口站/桌面访问方式规避隔离。 [S01] [S11]

**推论：** 权限身份、会话位置、窗口站/桌面访问权是不同约束。提升到管理员或 LocalSystem 不会自动选定目标用户、接管其输入桌面，或将普通 UI 变成锁屏 UI。应用中的线程/消息循环存在，也不能证明用户可看到它。 [S01] [S02] [S03] [S06]

### 2.2 状态矩阵

下表中的“后台继续”只讨论会话生命周期，不承诺电源、网络、第三方应用或具体 API 的持续可用性。

| 场景 | 已核实的生命周期事实 | 对 EzWinCommand 的推论 / 边界 | 证据 |
|---|---|---|---|
| 用户已登录、普通桌面可交互 | 用户会话及其交互窗口站存在；活动输入桌面接收输入 | 桌面能力具备必要环境，但仍需满足 API 权限、线程和目标条件 | [S02] [S03] [S08] |
| 锁屏 | 不关闭打开的应用；锁屏与解锁分别有 WTS 事件；显示安全桌面 | 普通后台逻辑可以继续存在；不能据此承诺按键注入、窗口操作、锁屏 UI 或所有媒体 API 可用 | [S04] [S05] [S06] [S09] |
| 用户注销 | 注销完成时，该交互用户登录会话中的进程被终止；窗口应用有会话结束通知 | 隐藏窗口、托盘、无控制台都不构成跨注销存活保证；不能把这些外观状态当成系统服务 | [S07] |
| 开机后尚无人交互登录 | 自动启动服务的生命周期可从开机延续到关机；`LockWorkStation` 等交互调用另有“用户已登录”前提 | 可提供经核验的机器级后台工作，但不存在可直接假定的已认证目标用户应用桌面；登录画面/控制台会话本身不代表该用户已登录 | [S29] [S05] [S10] [S11] |
| 某用户已注销、其他用户仍登录 | 会话按 ID 区分，其他会话有自己的窗口站与桌面 | 不能把某用户注销简化为整机无人登录；失效与清理应针对目标会话 | [S02] [S08] [S09] |
| RDP 断开连接 / 用户切换 | `WTSDisconnected` 描述用户仍登录但客户端未活动连接的状态；连接、断开、注销通知不同；切换账户可以保留原应用 | 断开不等于退出；进程保留也不意味着控制台显示器、输入或设备资源照常可用；管理员超时注销策略另行核验 | [S04] [S09] [S21] |
| 多个本地 / 远程会话 | 每个会话有会话 ID 和自己的交互窗口站；物理控制台查询只返回当前连接物理控制台的会话 | 远端动作必须有目标会话规则，不能以“当前用户”隐式代表所有会话；同一账户也不应被直接等同于唯一会话 | [S02] [S08] [S10] |

**官方事实：** `Logging Off` 说明注销请求存在通知、取消等过程；上述“进程终止”指实际完成的注销，不表示收到注销意图后就已完成清理。 [S07]

**建议：** 分别记录“用户是否登录、会话连接状态、锁定状态、目标桌面是否满足能力前提”，避免单一 `isUserActive` 布尔值。锁屏、睡眠、显示器关闭、远程断开也应采用不同状态；本次未核实睡眠/Modern Standby 下的执行保证。 [S05] [S09] [S10] [S21] [S22]

### 2.3 官方 API 事实与实现边界

| API / 通知 | 官方事实 | 决策含义（推论 / 建议） |
|---|---|---|
| `WTSGetActiveConsoleSessionId()` | 返回连接到物理控制台的会话 ID；无会话连接控制台（例如切换中）可返回 `0xFFFFFFFF`。 [S10] | 不能把它当作“已解锁用户”、全部 RDP 用户或“用户已经登录”的证明。 |
| `WTSRegisterSessionNotification(HWND, flags)` | 窗口可订阅本会话或所有会话的通知；接收 `WM_WTSSESSION_CHANGE`；RDS 依赖尚未就绪时可能失败；销毁前应取消注册。服务接收会话通知应使用 `HandlerEx`。 [S23] | 通知接入方式依进程类型而定；“接收到通知”不赋予目标桌面访问权。 |
| `WM_WTSSESSION_CHANGE` | 分开定义 LOGON、LOGOFF、LOCK、UNLOCK、CONSOLE/REMOTE CONNECT/DISCONNECT；`lParam` 是目标会话 ID，另有 DESKTOP_READY 事件。 [S09] | 应按会话路由与失效处理，不能把收到 LOGON 直接当作全部交互资源已就绪。 |
| `WTSQuerySessionInformation(..., WTSSessionInfoEx, ...)` | 返回 `WTSINFOEX`；Level 1 数据同时有 `SessionState` 与 `SessionFlags`。锁定标志可为 LOCK、UNLOCK、UNKNOWN；Windows 7 / Server 2008 R2 存在两标志反转的历史缺陷。 [S22] [S24] | 连接状态与锁定状态应分开；启动时可查询快照并结合事件，但快照与事件之间的竞态仍需设计。历史缺陷不应无条件套到现代 Windows。 |
| `LockWorkStation()` | 仅交互桌面进程可调用；用户须已登录且尚未锁定。非零返回表示异步操作已发起，不证明已锁定。 [S05] | 服务不能直接把该 API 当作无用户、任意会话通用锁屏命令；完成状态需另行确认。 |
| `WTSQueryUserToken(SessionId, ...)` | 获取指定会话已登录用户的主令牌；调用方必须是 LocalSystem 且具 `SE_TCB_NAME`，仅面向高度可信服务；令牌句柄须关闭。 [S11] | 不是普通用户进程、任意服务账户或普通管理员均可使用的无条件入口；不应为便利默认扩大权限。 |
| `CreateProcessAsUserW(...)` | 新进程使用令牌对应身份，并运行在令牌指定的会话；通常需 `SE_INCREASE_QUOTA_NAME`，可能需 `SE_ASSIGNPRIMARYTOKEN_NAME`。交互启动还涉及 `lpDesktop = winsta0\default` 及窗口站/桌面 DACL。默认行为不保证可见交互。 [S25] | “拿到 token 并创建进程”不等于桌面启动已完成；必须核对会话、访问权和初始化结果。 |
| `CreateProcessAsUserW` 的用户环境 | 不自动加载用户配置文件；`lpEnvironment = NULL` 时继承调用者环境，不自动替换为目标用户环境；不支持跨会话继承句柄。 [S25] | 从服务启动 Steam、通信软件或 URI 处理器时，不能假定 HKCU、环境、凭据上下文和 IPC 句柄均与桌面启动相同。具体 Shell/URI 激活行为尚未核实。 |

**证据解释：** `LockWorkStation` 页面有“没有可调用函数确定工作站是否锁定”的概括性表述，同时建议使用 WTS 通知；另一个官方 API 页面明确提供 `WTSINFOEX_LEVEL1.SessionFlags`。本研究分别记录其适用事实，不据前一句否认会话查询 API，也不把任意 WTS 连接状态等同于解锁。 [S05] [S21] [S22] [S24]

## 3. 系统级运行环境能否直接实现桌面能力

### 3.1 已核实的反例与边界

| 能力 / 调用 | 官方限制 | 针对项目的推论 |
|---|---|---|
| 普通窗口、窗口消息、钩子 | 服务不直接与用户交互；消息与钩子受同桌面边界约束。 [S01] [S03] | Session 0 服务创建自己的窗口，不等于在用户桌面显示 UI；不能将服务内窗口消息直接当作跨会话控制机制。 |
| 锁屏 | `LockWorkStation` 要求交互桌面及登录用户。 [S05] | 不能由“系统级可运行”推得“可直接锁任意目标用户”。 |
| 键盘 / 鼠标模拟 | `SendInput` 受 UIPI 限制，只能向相同或更低完整性级别的应用注入；返回值和 `GetLastError` 不说明是否因 UIPI 被阻止。 [S12] | 即使已处于用户会话，标准权限进程也不保证控制提升权限应用；这条 API 事实不构成跨 Session 0 或安全桌面输入的支持声明。 |
| 显示拓扑读取 | `QueryDisplayConfig` 要求 WDDM；无控制台会话/当前桌面访问权或处于远程会话时，文档列出 `ERROR_ACCESS_DENIED`。 [S13] | 不能承诺同一实现同时适用于服务、RDP 和本机控制台；不能把这条事实直接泛化成所有显示器电源、DDC/CI API 的结论。 |
| 用户应用启动 | `CreateProcessAsUserW` 需要令牌、会话、桌面访问权及用户环境处理；官方服务交互方案使用单独用户上下文程序。 [S01] [S25] | “服务创建了进程”与“用户看到了应用、应用正确连接其桌面资源”是不同结果。 |

**结论（推论）：** 系统级运行环境适合承担经核实不依赖交互桌面的工作；它不能作为所有桌面能力的直接执行环境。其间可以存在官方支持的间接协作方式，但采用哪种进程组合仍是项目决策。 [S01] [S03] [S05] [S13] [S25]

### 3.2 不从这些证据扩张出的结论

以下能力仍须按具体 API 核验：Core Audio 端点/会话、默认设备切换、媒体会话枚举与控制、Raw Input、关屏/亮屏通知、OLED 输入取消、Shell/URI 启动与第三方应用行为。上述 Session 0 证据既不能证明这些 API 全部可在服务中使用，也不能证明它们全部不可用。

**建议：** 后续能力清单至少记录“机器级 / 指定用户会话 / 本机控制台”“是否要求解锁”“所需权限”“锁屏、注销、断开后的失效语义”。这些是能力前提，不应与某种固定进程数绑定。建议依据为第 2、3 节已核实的会话和 API 差异。

## 4. WinUI 3 / Windows App SDK 运行与部署前提

### 4.1 平台与身份

**官方事实：**

- WinUI 3 随 Windows App SDK 交付，是面向桌面应用的 UI 框架，支持 C# / .NET 与 C++。官方概述声明 Windows 10 1809（17763）及以后，包括 Windows 11。支持技术最低版本不等于该 Windows SKU 仍在支持周期内；支持矩阵按 Windows App SDK 版本、OS 版本及服务类别列示。 [S14] [S15]
- Windows App SDK 的非打包/外部位置打包指南明确说明这类程序是桌面应用，而不是 UWP 应用；其 UI 可以是 WinUI 3、WPF、WinForms 等。不能把 UWP 的后台生命周期规则直接套到 WinUI 3。 [S17]
- Windows App SDK 1.1 的发布说明明确新增提升权限运行支持，但附有 OS servicing update 与功能限制。1.8 发布说明还区分旧 `Windows.Storage.Pickers` 在提升权限时的限制，与新 `Microsoft.Windows.Storage.Pickers` 对提升权限的支持。**“WinUI 3 一律不能以管理员运行”不是准确结论。** 1.1 的缺陷列表也不能无条件视为全部后续版本现状。 [S26] [S27]

**推论：** “管理员运行”“LocalSystem 身份”“服务/Session 0 宿主”“MSIX 包身份”是不同维度。提升权限支持不能作为 WinUI UI 可直接驻留 Session 0 并与用户交互的证据。 [S01] [S16] [S26]

### 4.2 两个独立的部署维度

**官方事实：** 打包方式与 Windows App SDK runtime 的部署方式是两个不同维度：可以采用 packaged、packaged with external location 或 unpackaged，并分别选择框架依赖或自包含；功能所需额外包仍须按文档检查。 [S16] [S18] [S19]

| 组合 | 已核实的运行 / 部署前提 |
|---|---|
| MSIX 打包 + 框架依赖 | 包清单声明 Framework 依赖；Framework 与其他 Main/Singleton 依赖的部署责任不同。通过 Deployment API 检查/初始化其他依赖；Store 与非 Store 的部署要求有所区别，自动初始化可由项目属性提供。 [S16] [S20] |
| 外部位置打包 / 非打包 + 框架依赖 | 安装所需 runtime MSIX 包（可由官方安装器或自定义安装器部署）；启动时必须通过 bootstrapper / 自动初始化接入 runtime，再使用 WinUI 等功能。不是仅复制业务 EXE 即可。 [S16] [S17] |
| MSIX 打包 + 自包含 | Windows App SDK Framework 内容随应用进入 MSIX；仍须注册 MSIX 包。部署概述列为无需该模式专门的 runtime 初始化步骤。 [S18] [S19] |
| 外部位置打包 / 非打包 + 自包含 | Windows App SDK 依赖放在应用本地；非打包自包含需要 UndockedRegFreeWinRT 支持，符合项目条件时自动初始化。部分 API 仍依赖额外 MSIX 包，需检查 `IsSupported` 或另行部署。 [S18] [S19] |

其他必要条件：

- **.NET 与 Windows App SDK 是两层依赖。** 官方自包含指南明确：.NET 应用还需按 .NET 自包含方式发布，才是完整自包含；`WindowsAppSDKSelfContained` 本身不等于携带 .NET runtime。通用部署指南写有 C# 需要 .NET 6 或以后，但这不能替代所选 SDK 版本的实际 .NET 目标与支持周期核验。 [S17] [S19] [S20]
- **原生运行库仍须处理。** 框架依赖指南要求打包应用的 VCLibs，及非打包/外部位置打包应用的 Visual C++ Redistributable；不能因为业务代码是 C# 就省略原生依赖。其他模式应按其自包含指南确认完整载荷。 [S16] [S17] [S19] [S20]
- **架构须匹配。** 官方提供 x86、x64、Arm64 runtime 安装器，并区分系统架构、Framework 与 Main/Singleton/DDLM 包的需求。不能将任意一个 runtime 安装器当成覆盖所有架构及插件依赖。 [S17] [S18]
- **机器上有包不等于每个用户已注册。** MSIX 的 staging 是机器级，registration 是用户级。以管理员部署过 runtime，不足以推断其他用户或 LocalSystem 运行上下文均能发现/使用相同包。后一句是按部署作用域得出的推论，具体服务上下文仍待核验。 [S16] [S17]
- **自包含改变更新责任。** 框架依赖部署共享 runtime 及其服务更新；自包含部署由应用发布者重新分发修复，载荷通常更大。它不改变 Windows 的会话、桌面和权限边界。最后一句是结合会话文档的推论。 [S01] [S03] [S18] [S19]

### 4.3 官方文档中的版本差异与未闭合问题

1. **默认部署模式表述存在差异。** 通用部署概述/自包含指南写“默认 framework-dependent”；1.8 发布说明的 NuGet Metapackage 段落又写默认体验类似启用 `WindowsAppSDKSelfContained`。本研究确认两种模式及其约束，不将其中一个“默认值”泛化到所有版本和模板。选定 NuGet 版本后还需核验其实际元包、组件包与初始化属性。 [S18] [S19] [S27]
2. **单文件发布说明不一致。** 部署概述和非打包指南称 Windows App SDK 1.5+ 的非打包自包含 WinUI 3 支持 `PublishSingleFile`，且首次启动解压依赖；自包含指南仍有“不能生成单文件 EXE”的表述。故不把“永远不支持单文件”或“任意模式只交付一个 EXE”写成结论；项目所选版本是否满足条件尚未核实。 [S18] [S19] [S28]
3. **服务宿主支持未获统一确认。** 已读部署页面不能证明任意 Windows App SDK 组件都支持 LocalSystem / Session 0；同样，未找到一条可覆盖所有非 UI 组件的“绝对禁止服务使用 Windows App SDK”定义。可确认的限制是服务无法直接与用户交互，而非所有 SDK 调用都绝对不可运行。 [S01] [S16] [S17] [S19]

## 5. 风险与未核实项

### 5.1 已知风险

| 风险 | 证据与影响 |
|---|---|
| 把高权限当成桌面可达性 | Session 0、桌面边界和 API 前提相互独立；可能出现命令已接收、窗口不可见或操作作用于错误上下文。 [S01] [S03] [S05] [S25] |
| 会话变化与在途任务竞态 | 注销会终止用户进程，事件按会话区分；状态查询成功后到实际执行前仍可能变化。这一竞态是推论，应设计可重查和可归属的失败。 [S07] [S09] [S22] |
| 多用户下 IPC 越权 | 官方交互式服务文档要求恰当 IPC ACL，并提及按会话 ID 区分多个用户程序；不能只靠知道管道名即允许调用系统权限。 [S01] |
| 令牌及高权限面扩大 | `WTSQueryUserToken` 专用于高度可信服务，要求 LocalSystem / `SE_TCB_NAME`；用户令牌泄漏是官方明确警告。 [S11] |
| 仅在开发机正常 | 缺 runtime、用户注册、VC++ / .NET 或架构不符均影响部署；开发机已安装 SDK 并不构成目标机安装验收。最后一句是推论。 [S16] [S17] [S19] [S20] |
| 更新破坏运行连续性 | 官方部署指南的强制部署选项会关闭相关 runtime 包进程；自包含又需应用自己交付修复。不能只以“GUI 可更新”代表后台任务不会中断。 [S17] [S18] [S20] |

### 5.2 未核实 / 待用户决策（独立清单）

| 编号 | 未解决事项 | 后续所需证据或决策 |
|---|---|---|
| U1 | Core Audio、媒体会话、默认音频设备切换在锁屏、无人登录、RDP、多用户下的具体行为 | 按实际选用 COM/WinRT/API 获取官方定义、权限和会话范围；不能由本研究代替。 |
| U2 | Raw Input、显示器电源、DDC/CI、亮屏事件、OLED 工作流在各种桌面/驱动/会话下的可用性 | 分别核验 API、驱动与控制台条件；`QueryDisplayConfig` 事实不是这些能力的统一证明。 |
| U3 | 从指定会话启动应用、URI、已打包应用以及第三方单实例软件的完整行为 | 核验 Shell/激活 API、用户配置文件、目标会话与应用自己的实例策略；`CreateProcessAsUserW` 成功不足以覆盖这些语义。 |
| U4 | 具体 Windows App SDK / .NET 版本、最低 Windows SKU 和服务周期 | 用户先确认支持范围，再核对准确版本要求；通用 `.NET 6+` 文档不是当前技术选型。 |
| U5 | 所选 SDK 的非 UI 组件是否支持指定服务账户 / Session 0 | 需要该组件的明确官方支持条件、包注册及初始化要求；目前无统一承诺。 |
| U6 | 所选 SDK/模板的实际默认部署模式及单文件发布边界 | 解决第 4.3 节官方页面差异；本工单未通过构建或运行验证。 |
| U7 | 睡眠、休眠、Modern Standby、断网及 RDP 超时注销策略对持续运行的影响 | 独立阅读电源/会话策略文档；本次不承诺“锁屏后永远在线”。 |
| U8 | 安装签名/信任、Store/离线/企业策略、所有用户注册、runtime 及插件更新事务 | 选定分发方式后核验；本研究未给出可直接实施的安装器规格。 |
| U9 | 产品是否需要无人登录/注销后持续服务、目标用户如何选定、锁屏允许哪些远程动作 | 属于产品与安全决策；将影响拓扑，但平台资料不能代替用户作答。 |

## 6. 针对本项目的建议（待确认，不是架构决策）

1. **先确定持续运行的产品边界。** 区分“窗口关闭后继续”“锁屏后继续”“RDP 断开后继续”“注销后继续”“开机无人登录也继续”，逐能力回答，而不是笼统要求后台常驻。依据：第 2 节生命周期矩阵。 [S04] [S07] [S10] [S21]
2. **给能力标注运行前提与目标。** 在后续插件契约讨论中考虑目标用户/会话、控制台要求、锁定状态要求、权限、会话丢失时的取消/失败语义。不要把 API 失败统一呈现成网络失败。依据：`LockWorkStation`、`QueryDisplayConfig` 与创建用户进程的明确差异。 [S05] [S13] [S25]
3. **保留至少三类方案进入后续决策。** 下表只比较已核实边界，没有指定首选。 [S01] [S07] [S11] [S16] [S25]

   | 待比较方案 | 可覆盖的需求范围（推论） | 仍需回答 |
   |---|---|---|
   | 仅在用户会话运行宿主，GUI 生命周期另定 | 在该用户登录期间运行桌面相关能力；锁屏本身不要求应用退出 | 注销后的产品行为、开机启动、多会话路由 |
   | 系统服务 + 按需/常驻的用户会话执行端，GUI 另定 | 服务可独立于用户登录生命周期承接后台职责；交互执行在目标会话完成 | IPC 授权、令牌/启动机制、无用户及会话切换行为、安装复杂度 |
   | 不直接访问桌面的系统级宿主 | 仅承诺逐 API 已核实可在该环境执行的机器级能力 | 首批插件是否接受该能力子集；UI、应用启动和控制如何补齐 |

4. **将 GUI 生命周期与能力执行生命周期分别讨论。** 官方事实证明的是“服务不可直接交互”，不等于必须由 WinUI GUI 进程执行所有用户会话能力，也不等于必须采用某个固定进程数量。现有“核心与 GUI 独立进程 + IPC”继续保持建议状态。 [S01] [S03] [S17]
5. **把部署选型拆成清单再决策。** 分别确认 SDK/.NET 版本、OS/SKU、x86/x64/Arm64、包身份、runtime 部署模式、初始化、每用户注册、VC++ 依赖及更新责任；不要把“选择 WinUI 3”理解为“必须 Store / 必须 MSIX / 已天然拥有后台服务”。 [S14] [S16] [S17] [S18] [S19] [S20]
6. **将本研究作为约束输入，而非实现授权。** 待用户决定 U9 和运行拓扑后，再为已选方案安排针对锁屏/解锁、注销/重新登录、开机未登录、RDP 断开、快速用户切换、提升权限目标应用、干净机器部署的验证工单。本次未创建或执行这些验证。

## 7. 实际查阅的一手来源索引

以下页面均已在本次调研中实际抓取并阅读正文或相关 API 段落；均为 Microsoft 第一方资料。除 S04 的官方支持补充外，技术结论来自 Microsoft Learn。链接为本次成功访问的地址，避免将已迁移的旧 `deploy-overview` / `deploy-self-contained-apps` 地址当作有效证据。

| 编号 | 页面 / 已阅读重点 |
|---|---|
| [S01] | Interactive Services：Vista 起禁止直接交互、Session 0、间接 GUI/IPC、LocalSystem 警告 |
| [S02] | Window Stations：窗口站归属会话、每会话 WinSta0、交互与非交互区别 |
| [S03] | Desktops：同桌面消息/钩子、活动输入桌面、安全桌面访问边界 |
| [S04] | Microsoft Support：Sign out or lock 区别、切换账户保留应用 |
| [S05] | LockWorkStation：交互桌面/登录前提、异步返回、WTS 通知 |
| [S06] | Assistive Technology Registration：锁屏/登录安全桌面及特殊注册边界 |
| [S07] | Logging Off：会话结束通知、注销用户进程终止 |
| [S08] | Remote Desktop Sessions：会话 ID、多交互用户、每会话窗口站 |
| [S09] | WM_WTSSESSION_CHANGE：按会话区分登录、注销、锁定、解锁与连接事件 |
| [S10] | WTSGetActiveConsoleSessionId：物理控制台范围及无效 ID |
| [S11] | WTSQueryUserToken：LocalSystem / SE_TCB_NAME、服务 Session 0、令牌安全 |
| [S12] | SendInput：UIPI 与完整性级别限制、返回值诊断边界 |
| [S13] | QueryDisplayConfig：WDDM、控制台/桌面/远程会话访问限制 |
| [S14] | WinUI 3：桌面框架、C#/C++、Windows 10 1809 / 17763 技术基线 |
| [S15] | Windows App SDK and supported Windows releases：版本/SKU/服务类别支持范围 |
| [S16] | Deployment architecture：Framework/Main/Singleton/DDLM、bootstrapper、用户注册作用域 |
| [S17] | Framework-dependent unpackaged deployment：runtime、.NET/VC++、架构、安装与初始化 |
| [S18] | Windows App SDK deployment overview：两种 runtime 模式、初始化矩阵、架构、更新责任 |
| [S19] | Self-contained deployment：WindowsAppSDKSelfContained、.NET 独立依赖、额外包、UndockedRegFreeWinRT |
| [S20] | Framework-dependent packaged deployment：Framework 清单依赖、Deployment API、VCLibs |
| [S21] | WTS_CONNECTSTATE_CLASS：连接状态与断开状态定义 |
| [S22] | WTSINFOEX_LEVEL1_A：SessionState / SessionFlags、锁定/解锁/未知值及旧系统缺陷 |
| [S23] | WTSRegisterSessionNotification：通知范围、服务 HandlerEx、注册时序 |
| [S24] | WTSINFOEXA：WTSSessionInfoEx 查询结果与 Level 1 数据 |
| [S25] | CreateProcessAsUserW：身份/会话、权限、桌面 DACL、环境/配置文件/句柄边界 |
| [S26] | Windows App SDK 1.1 release notes：历史版本提升权限支持与限制 |
| [S27] | Windows App SDK 1.8 release notes：NuGet Metapackage 部署表述、新旧 picker 的提升权限差异 |
| [S28] | Distribute an unpackaged WinUI 3 app：非打包前提、包身份、单文件发布说明 |
| [S29] | About Services：后台运行机制、自动启动服务生命周期 |

[S01]: https://learn.microsoft.com/en-us/windows/win32/services/interactive-services
[S02]: https://learn.microsoft.com/en-us/windows/win32/winstation/window-stations
[S03]: https://learn.microsoft.com/en-us/windows/win32/winstation/desktops
[S04]: https://support.microsoft.com/en-us/surface/setup/sign-in-to-and-out-of-your-surface
[S05]: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-lockworkstation
[S06]: https://learn.microsoft.com/en-us/windows/win32/winauto/ease-of-access---assistive-technology-registration
[S07]: https://learn.microsoft.com/en-us/windows/win32/shutdown/logging-off
[S08]: https://learn.microsoft.com/en-us/windows/win32/termserv/terminal-services-sessions
[S09]: https://learn.microsoft.com/en-us/windows/win32/termserv/wm-wtssession-change
[S10]: https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-wtsgetactiveconsolesessionid
[S11]: https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/nf-wtsapi32-wtsqueryusertoken
[S12]: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput
[S13]: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig
[S14]: https://learn.microsoft.com/en-us/windows/apps/winui/winui3/
[S15]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/support
[S16]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/deployment-architecture
[S17]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/deploy-unpackaged-apps
[S18]: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/deploy-overview
[S19]: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps
[S20]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/deploy-packaged-apps
[S21]: https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ne-wtsapi32-wts_connectstate_class
[S22]: https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfoex_level1_a
[S23]: https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/nf-wtsapi32-wtsregistersessionnotification
[S24]: https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfoexa
[S25]: https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-createprocessasuserw
[S26]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-notes/windows-app-sdk-1-1
[S27]: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-notes/windows-app-sdk-1-8
[S28]: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/unpackage-winui-app
[S29]: https://learn.microsoft.com/en-us/windows/win32/services/about-services
