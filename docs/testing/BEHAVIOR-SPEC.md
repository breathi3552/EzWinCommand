# EzWinCommand 全系统需求行为契约规范 (BEHAVIOR-SPEC.md)

> **版本**：v3.0 (Behavior-First Testing Baseline)  
> **真相源依据**：`docs/feature-inventory.md`, `docs/architecture.md`, `docs/planning/plugin-platform/map.md`, `tickets/S-001`, `tickets/S-002`, `tickets/D-001` ~ `D-004`  
> **核心准则**：不以“测试全绿”为目标，严禁修改需求期望去迎合现有代码实现！凡是现有代码与原始需求冲突之处，后续测试必须严格按原始需求断言并标记为预期失败（strict xfail），如实暴露需求符合度差距。

---

## 目录

1. [第一部分：测试分层与裁决准则](#第一部分测试分层与裁决准则)
2. [第二部分：原始需求继承与演进对照说明](#第二部分原始需求继承与演进对照说明)
3. [第三部分：read 级规则折叠表 (Folded Examples)](#第三部分read-级规则折叠表-folded-examples)
4. [第四部分：test 级公共接缝行为契约清单](#第四部分test-级公共接缝行为契约清单)
   - [域 1：Protocol & Host 控制面](#域-1protocol--host-控制面)
   - [域 2：Official Plugins 官方插件业务行为](#域-2official-plugins-官方插件业务行为)
   - [域 3：Desktop Client 桌面管理端](#域-3desktop-client-桌面管理端)
   - [域 4：Mobile Client 移动控制端](#域-4mobile-client-移动控制端)

---

## 第一部分：测试分层与裁决准则

依据 `skill://behavior-first-testing` 准则，全仓所有需求与规则按检验成本由低到高严格划分为三级，消除无价值的实现绑定测试：

```text
                  ┌─────────────────────────────────────────────────────────┐
                  │                 test 级：可执行行为测试                  │
                  │   仅守卫 Keep Bar（系统边界/安全鉴权/时序退避/输入空间/回归）   │
                  └────────────────────────────┬────────────────────────────┘
                                               │ 未跨过 Keep Bar / 成本倒挂
                  ┌────────────────────────────▼────────────────────────────┐
                  │                read 级：文档与意图走读 (默认)              │
                  │       业务输入输出示例表、状态机合法跃迁、静态默认配置        │
                  └────────────────────────────┬────────────────────────────┘
                                               │ 类型系统天然保障
                  ┌────────────────────────────▼────────────────────────────┐
                  │                  type 级：编译器类型保障                │
                  │         强类型 DTO 结构、不可为空约束、枚举完备性          │
                  └─────────────────────────────────────────────────────────┘
```

### 1.1 分层准则与 Keep Bar

1. **`type` 级（编译器保证）**：
   - C# 与 TypeScript 编译器及集中式包管理天然保证的规则：结构字段完整性、非空引用安全性（C# `#nullable enable` / TS `strict: true`）、枚举穷举性、DTO 属性绑定。
   - **处置**：严禁为此类规则编写自动化测试（如测试构造函数赋值、getter 返回值是否有效、序列化 DTO 类型是否匹配等）。
2. **`read` 级（文档走读，默认层级）**：
   - 规则清晰、无分支组合爆炸的纯数据映射、简单图标/文案枚举、静态默认配置。
   - **处置**：收敛到本文档第三部分的“折叠表（Folded Examples）”中走读比对，不建立独立自动化单测。
3. **`test` 级（自动化行为契约测试）**：
   - 仅当规则满足以下 **Keep Bar** 之一时，才允许建立可执行测试：
     - **外部系统边界**：网络 HTTP/SSE 协议报文、mDNS RFC 广播报文、JSON 磁盘原子写、Windows Core Audio/Win32/GSMTC/进程启动等 OS 交互边界。
     - **高代价与不可逆故障**：配对鉴权与防爆破锁定、Device Key 凭据签发与即时吊销断流、未授权访问拦截、应用启动严格白名单。
     - **隐蔽逻辑与并发时序**：单调递增 `revision` 快照补偿、SSE 心跳保持与断线退避重连、滑块 100ms 防抖节流与操作失败自动回滚、OLED 护屏多源唤醒冲突。
     - **大输入空间与协议解析**：mDNS Dns-SD 编解码、声明式 UI 控件树动态绑定解析器（`$state.xxx`）。
     - **历史回归与跨端一致性**：双端 11 声明式组件保真度、跨进程拉起与单实例互斥。

### 1.2 缺陷绝不迎合铁律（Strict xfail on Defect）

在执行契约测试时，若现有代码实现与需求规范存在冲突：
1. **绝对禁令**：严禁修改测试期望值、严禁弱化断言、严禁修改业务代码打补丁迎合错误实现！
2. **统一 Strict xfail 标记**：
   - **.NET 8 (xUnit)**：使用自定义特性 `[Fact(Skip = "STRICT_XFAIL: <原因与需求ID>")]` 或特定契约断言，在测试运行中如实标记并记录为已知缺陷；若后续修复该 Bug，测试必须变绿才算彻底闭环。
   - **Mobile (Vitest)**：使用 `it.fails('规则描述', () => { ... })`（Vitest 原生 strict xfail：若代码真存在缺陷断言失败则测试组通过；若代码修好使断言通过，则 `it.fails` 反转红灯提示移除标记）。
3. **变异检验（Bite-check）**：任何新增或保留的测试，在代码正常通过后，必须临时反转关键判断条件，确认测试**必定变红**，随后恢复。绝不允许存在“假绿灯”测试。

---

## 第二部分：原始需求继承与演进对照说明

从历史基线（`feature-inventory.md`）重构至全新插件平台（`architecture.md`, `S-001`, `S-002`, `D-001`~`D-004`），各能力矩阵的继承、重定义与废弃关系如下：

### 2.1 硬性继承的用户核心需求 (Inherited Core Requirements)

以下条目在新版中**原样继承**，是系统必须完全达成的硬性标准：

| 领域 | 原始需求 ID | 核心硬性约束 |
|---|---|---|
| **配对与安全** | `PAIR-03`, `PAIR-04` | 配对码必须为严格 4 位 ASCII 数字（`^\d{4}$`），仅本机管理界面可读取真实明文码，远端 HTTP 接口严禁泄漏明文码。 |
| **防爆破** | `PAIR-08`, `PAIR-09` | 配对失败次数累计达到上限（5 次）必须进入锁定冷却（30 秒）；请求有效时长约 300 秒，超时作废。 |
| **凭据与撤销** | `PAIR-07`, `PAIR-16`, `DEV-04`, `DEV-10` | 每台配对设备独立持久化 Device Key；撤销某设备后，该设备后续受保护请求立即 401，且其当前活动的 SSE 长连接必须被服务端立即强制中断断流，其他设备不受影响。 |
| **自撤销** | `DEV-05`, `DEV-15` | 设备撤销自身时，本地凭据立即销毁并切入终止态，避免并发请求与 SSE 报错覆盖正常退出。 |
| **音量调节** | `AUDIO-01` ~ `AUDIO-06` | 系统主音量范围 0–100；滑块支持本地拖动实时预览；高频变动必须经过 ~100ms 防抖节流；命令失败必须回滚至上一服务端权威值；调节期间外部推送不应导致滑块抖动。 |
| **音频端点** | `AUDIO-07` ~ `AUDIO-14` | 独立枚举输出（Render）与输入（Capture）设备；切换必须基于 endpoint_id；媒体切换覆盖 Console/Multimedia，电竞切换覆盖三种角色。 |
| **OLED 护屏** | `OLED-01` ~ `OLED-16` | 触发后先在本机弹出 5 秒置顶倒计时窗口；倒计时结束触发 `SC_MONITORPOWER` 全局关屏；屏幕亮起检测（GUID_MONITOR_POWER_ON）触发 60 秒再保护倒计时；**任意键盘按键**或**倒计时窗口取消按钮**立即结束护屏；鼠标移动与点击不得退出护屏。 |
| **应用与电竞** | `GAME-01` ~ `GAME-16` | 严格白名单机制；进电竞模式步骤为：切耳机音频 -> 检查/唤起 YY 并进指定纯数字房间 -> 启动 Steam/CS2；任一步失败立即中止（首错停止，Fast-Fail）。 |
| **会话恢复** | `NET-12` ~ `NET-14`, `APP-15` | 移动端本地加密存储多台电脑会话；启动自动尝试恢复最近连接；发现真实 IP 漂移（同一 server_id）自动无缝更新目标地址并重连。 |

### 2.2 架构重构显式替代点 (Explicit Architectural Shifts)

以下机制被新版平台架构显式重定义，旧实现机制彻底废弃：

| 模块 | 旧版机制 (`feature-inventory.md`) | 新版重定义机制 (`S-001`, `S-002`, `D-001`~`D-003`) | 替代理由 |
|---|---|---|---|
| **命令执行模型** | 异步长任务（`CMD-05`~`CMD-18`）：HTTP 202 Accepted + `command_id` + 轮询 GET `/api/tasks/{id}` | **单一同步等待执行模型**（`D-001`）：`POST /api/v3/commands/{p}/{c}` 直接等待执行完成返回 `CommandResult`；服务端独立 CancellationToken（默认 30s，不随客户端断连取消）。 | 彻底消除客户端轮询状态机与跨设备任务查询复杂度；保障手机息屏命令仍完整执行。 |
| **管理界面形态** | 本地浏览器静态 Web 控制页（`WEB-01` ~ `WEB-13`） | **原生 WinUI 3 桌面管理端**（`EzWin.Desktop`，单目录非打包按需进程） | 获得原生 Windows 体验，双进程常驻后台托盘 + 按需拉起桌面窗口，关闭窗口释放全部 UI 内存。旧 Web 代码全部作废。 |
| **插件加载模型** | 本地 Python 反射加载（`PLUG-01` ~ `PLUG-13`） | **.NET 8 独立插件 + 宿主 ALC 隔离**（`D-001`, `D-002`）：依赖 `PluginAbstractions`，独立 ALC 加载，支持 `.ezplugin` 导入与热启停。 | 消除 Python 依赖，保障 Win32/COM 亲和性，实现放文件即用与 Staging 秒级重启自更新。 |
| **客户端控制界面** | 针对媒体/OLED 的特例卡片（`APP-09`, `APP-10`, `PLUG-13`） | **11 类通用声明式 UI 组件原语**（`D-003`）：3 容器 + 3 展示 + 5 交互，由插件以 JSON 树声明，双端通用引擎渲染。 | 新增或修改插件无需修改或重新编译手机 App 与桌面端。 |
| **通信协议** | v2 扁平路由与双轨通信 | **v3 统一控制面**：公开端点 `/api/v3/*` + 本机 Loopback 专属管理端点 `/api/v3/admin/*`；单条全局多路复用 SSE 流（`/api/v3/events`）。 | 桌面端与移动端消费完全一致的协议和状态。 |

### 2.3 潜在张力与高风险盲点清单（后续测试重点拷问）

在通读需求与架构规范时发现，以下领域极易在代码实现中产生“偷工减料”或“与规范背离”，必须作为后续编写测试时的重点拷问对象：

1. **[RISK-01] 客户端断开连接时服务端命令执行的持久性 (D-001 / CMD-19)**：
   - *规范*：`CommandDispatcher` 传入插件 `ExecuteAsync` 的 `CancellationToken` 必须独立绑定命令自身超时（30s）与宿主退出信号，**严禁使用 ASP.NET Core 的 `HttpContext.RequestAborted`**！
   - *风险*：若直接绑定 `HttpContext.RequestAborted`，手机端点击“进入电竞模式”后立刻息屏或锁屏断网，会导致电脑端长耗时任务在半途中被取消中断。
2. **[RISK-02] 真实端口绑定与 Identity 局域网暴露 (S-002 Ticket 18)**：
   - *规范*：Host 启动必须实际监听 `0.0.0.0:8080`，`GET /api/v3/identity` 必须返回宿主实际绑定的端口（8080）与有效的局域网 IPv4 地址列表，严禁返回 `port: null` 或仅返回 127.0.0.1。
   - *风险*：在测试或默认启动时回退至 `5000` 或 `port: null`，导致移动端无法建立局域网连接。
3. **[RISK-03] 桌面端静默吞异常与错误横幅可见性 (S-002 Ticket 21)**：
   - *规范*：桌面端 `ControlDashboardViewModel` 严禁使用空 `catch` 块吞掉命令执行失败或控件构建异常；命令执行返回 `Success == false` 必须将错误提示传递到界面错误横幅。
   - *风险*：代码中存在 `catch { VisualElement = null }` 或未捕获的错误导致用户点击按钮完全无反馈。
4. **[RISK-04] OLED 护屏的严格退出判定 (OLED-08, OLED-10 / Ticket 17)**：
   - *规范*：护屏循环**仅允许键盘按键或窗口取消按钮结束**；鼠标移动或点击必须被明确过滤，不得退出护屏。
   - *风险*：Win32 全局钩子误将鼠标移动或鼠标点击作为唤醒退出信号，导致稍微晃动鼠标护屏就异常退出。
5. **[RISK-05] 声明式 UI 动态绑定与空状态保真度 (S-002 Ticket 24, 25, 27)**：
   - *规范*：按钮的 `Icon` 支持 `$state.playPauseIcon` 动态切换；无封面时 `Image` 优雅降级渲染 `music` 等占位图标框（不得空白）；`Slider` 必须展示 `Label` 与 `"{Value}{Unit}"`。
   - *风险*：渲染器缺少 `$state` 图标解析逻辑，导致媒体卡片图标始终为静态默认字符。
6. **[RISK-06] 局域网鉴权边界与 Loopback 伪造防御 (DEV-09 / S-001)**：
   - *规范*：Loopback 本机免密特权必须严格判定 `Connection.RemoteIpAddress` 为有效回环地址；严禁允许局域网外部客户端通过伪造任何 HTTP Header（如以前的 `X-EzWin-Simulated-Remote-Ip`）绕过 Bearer Token 校验。

---

## 第三部分：read 级规则折叠表 (Folded Examples)

以下规则属于纯静态数据映射、确定性文案或无复杂分支的默认配置。**不再编写低价值自动化测试**，改由本表作为工程走读与代码审查的核验标准：

### 表 1：11 类通用声明式 UI 组件定义与默认属性映射

| 组件类型 | 容器/角色 | 关键字段与类型 | 默认行为与渲染规范 |
|---|---|---|---|
| `Section` | 容器 | `title: string?`, `collapsible: bool?`, `collapsed: bool?` | 区块卡片；当 `collapsible: true` 时呈现展开/折叠三角标；默认展开。 |
| `Row` | 容器 | `justify: "start"\|"center"\|"end"\|"space-between"\|"space-around"`, `spacing: "sm"\|"md"\|"lg"` | 水平横向布局；子组件按水平轴顺序排列；默认 `spacing: "md"`。 |
| `Column` | 容器 | `align: "start"\|"center"\|"end"\|"stretch"`, `spacing: "sm"\|"md"\|"lg"` | 垂直纵向布局；子组件垂直排列；默认 `align: "stretch"`。 |
| `Text` | 展示 | `value: string`, `variant: "title"\|"subtitle"\|"body"\|"caption"\|"badge"` | 文本展示；支持 `$state.xxx` 动态替换；`title` 为大号加粗，`caption` 为灰色辅助字，`badge` 为胶囊底色。 |
| `Image` | 展示 | `source: string?`, `icon: string?`, `size: "sm"\|"md"\|"lg"` | 当 `source` 命中 `$state.xxx` 且获取到 Hash 时请求 `/api/v3/resources/{hash}`；若为空则退化渲染 `icon` 占位框。 |
| `Progress` | 展示 | `value: number\|string`, `max: number?`, `label: string?` | 进度条；支持 `$state.xxx` 数值绑定；`max` 默认为 100；上方显示 `label` 与 `value/max`。 |
| `Button` | 交互 | `command: string`, `label: string?`, `icon: string?`, `variant: "primary"\|"secondary"\|"danger"`, `confirmText: string?` | 点击后向宿主发送命令；执行中进入 Disabled Loading 防重态；若有 `confirmText` 弹窗确认；`icon` 支持动态绑定。 |
| `Input` | 交互 | `command: string?`, `field: string?`, `inputType: "text"\|"number"\|"password"`, `placeholder: string?`, `defaultValue: string?` | 文本/数值输入；带 `command` 时独立提交；带 `field` 时供同一容器内的 `Button` 打包聚合提交。 |
| `Switch` | 交互 | `command: string`, `value: bool\|string`, `label: string?` | 布尔开关；绑定 `$state.xxx`；切换时携带新布尔值调用 `command`。 |
| `Select` | 交互 | `command: string`, `value: string`, `label: string?`, `options: Array<{label, value}> \| string` | 下拉框；`options` 支持静态数组或绑定 `$state.xxx` 动态数组（兼容 `{id, name}` 与 `{value, label}` 格式）。 |
| `Slider` | 交互 | `command: string`, `value: number\|string`, `min: number`, `max: number`, `step: number`, `unit: string?`, `label: string?` | 连续数值滑块；客户端内置 100ms 节流发送、拖动跟手预览、外部推送跳变抑制与失败回滚。 |

### 表 2：系统与插件标准错误码映射 (Error Codes)

| 错误码常量 | HTTP 状态码 | 触发条件 | 客户端标准呈现/处理动作 |
|---|---|---|---|
| `UNAUTHORIZED` | 401 | 缺失 Bearer 凭据或 Device Key 不匹配 | 弹出提示，清除本地会话，退回到配对与连接主页。 |
| `FORBIDDEN` | 403 | 非本机 Loopback 尝试访问 `/api/v3/admin/*` 管理端点 | 提示禁止访问，本机专属接口不接受局域网远程调用。 |
| `PLUGIN_NOT_FOUND` | 404 | 请求的 `pluginId` 不存在或未被加载 | 提示插件未找到，刷新能力目录。 |
| `PLUGIN_DISABLED` | 400 | 请求的插件处于已禁用状态 | 提示插件已禁用，禁止调用其能力。 |
| `COMMAND_NOT_FOUND`| 404 | 插件内不存在指定的 `commandId` | 提示命令不存在。 |
| `SCHEMA_VALIDATION_FAILED` | 400 | 命令入参未通过该命令声明的 JSON Schema 校验 | 返回校验失败字段列表，提示输入格式错误。 |
| `COMMAND_TIMEOUT` | 504 | 插件执行命令超出预定超时时间（默认 30s） | 提示命令执行超时，宿主主动终止等待。 |
| `PAIRING_LOCKED` | 429 | 配对失败次数达到上限（5次）进入冷却 | 显示锁定倒计时（30秒），暂时禁用配对码提交按钮。 |
| `PAIRING_EXPIRED` | 400 | 配对请求超出有效时间（300秒） | 提示配对码已失效，要求刷新配对流程。 |

### 表 3：桌面 WinUI 3 语义图标字符映射 (Segoe Fluent Icons)

| 图标名 (`icon`) | 映射 Unicode 字符 | 备用 Emoji/文字 | 用途 |
|---|---|---|---|
| `play` | `\uE768` | ▶ | 媒体播放 |
| `pause` | `\uE769` | ⏸ | 媒体暂停 |
| `skip-prev` | `\uE892` | ⏮ | 上一首 |
| `skip-next` | `\uE893` | ⏭ | 下一首 |
| `shield-moon` / `display` | `\uE708` | 🌙 | OLED 护屏 |
| `rocket` / `launch` | `\uE768` | 🚀 | 应用启动 |
| `esports` / `gamepad` | `\uE7FC` | 🎮 | 电竞模式 |
| `volume` / `audio` | `\uE767` | 🔊 | 音量与音频 |
| `music` | `\uEC4F` | 🎵 | 默认音乐封面占位 |

---

## 第四部分：test 级公共接缝行为契约清单

每个契约条目均严格遵守：
- **最小公共接缝 (Seam)**：真实 HTTP/SSE 端点、真实对外接口（`IPlugin`）、真实客户端公共控制器/渲染器；
- **真实生产协作**：自有业务组件真实运行，严禁 Mock 自身实现细节；
- **外部边界替身**：仅允许隔离 OS 硬件（声卡/显示器电源）、Win32 API、真实网络套接字与时钟；
- **断言可观察结果**：断言 HTTP 状态与报文、SSE 推送序列、文件原子落盘状态、UI 控件可观察状态与发出的命令载荷。

---

### 域 1：Protocol & Host 控制面

涵盖 `SYS-*`, `NET-*`, `AUTH-*`, `DEV-*`, `DATA-*`, `D-001`~`D-003`, `S-001`, `S-002`。  
**公共接缝**：通过 ASP.NET Core `WebApplicationFactory<Program>` 或真实绑定本地端口向 Host 发起真实 HTTP + SSE 通信。  
**外部替身**：系统开机自启注册表、Windows 防火墙命令执行器。

```text
Host 测试公共接缝：
[Test Runner Client]
       │ HTTP / SSE
       ▼
[Kestrel Routing & Auth Middleware] ── (真实拦截鉴权与 Loopback 判定)
       │
[ApiEndpoints (/api/v3/*, /api/v3/admin/*)]
       │
[PluginManager / StateHub / DeviceStore / PairingManager] ── (真实持久化与调度)
       │
[External Seams替身: IStartupRegistrationService, IFirewallRuleService]
```

#### 契约清单

- **`HOST-01`：单实例会话互斥保护 (SYS-01, SYS-08)**
  - *前置条件*：同用户交互会话已有一个 `EzWin.Host` 进程持有 `SingleInstanceGuard` 互斥体。
  - *操作*：启动第二个宿主实例。
  - *期望*：第二个实例检测到互斥体被占用，优雅记录日志并退出，退出码为 0，不破坏已有实例。
- **`HOST-02`：真实端口绑定与 Identity 局域网暴露 (SYS-02, NET-02, S-002 T18)**
  - *前置条件*：宿主启动，默认未显式配置端口。
  - *操作*：发送 `GET /api/v3/identity`。
  - *期望*：返回 HTTP 200，报文包含 `serverId`（有效 UUID）、`serverName`、`protocolVersion == 3`、`port == 8080`，以及非空的 `addresses`（包含真实局域网 IPv4 列表），`port` 不得为 null。
- **`HOST-03`：配对全流程与 4 位码生命周期 (PAIR-01 ~ PAIR-11, NET-10)**
  - *前置条件*：手机端发起 `POST /api/v3/pairing/request`（携带 `deviceName`）。
  - *操作与期望*：
    1. 响应返回 `pairingId` 与 `expiresIn`（~300s），此时远端响应中**严禁包含配对码明文**。
    2. 本机管理接口 `GET /api/v3/admin/pairing/requests` 能够查询到该请求，且**仅在本机接口展示真实 4 位数字配对码**。
    3. 远端发送错误配对码 `POST /api/v3/pairing/verify`，失败次数递增，达到 5 次后返回 `429 Too Many Requests`（进入 30 秒锁定状态）。
    4. 远端发送正确 4 位配对码，返回 HTTP 200，并签发持久化的 `deviceKey` 与公开发行的 `deviceId`，请求状态转换为 `consumed`。
- **`HOST-04`：每设备独立凭据鉴权与 Loopback 特权隔离 (DEV-08, DEV-09, S-001)**
  - *前置条件*：已配对设备 A 持有 `deviceKey_A`，非本机 IP 请求受保护端点 `GET /api/v3/state`。
  - *操作与期望*：
    1. 不带 Token 发送请求：返回 HTTP 401 Unauthorized。
    2. 带非法 Token：返回 HTTP 401 Unauthorized。
    3. 带 `Authorization: Bearer deviceKey_A`：返回 HTTP 200。
    4. 来自 127.0.0.1 的请求：无需携带 Token 直接返回 HTTP 200（本机 Loopback 免密特权）。
    5. 来自非 Loopback 请求访问 `/api/v3/admin/*` 管理端点：哪怕携带普通 Bearer Token 也返回 HTTP 403 Forbidden（管理端点仅限 Loopback）。
- **`HOST-05`：设备撤销与活动 SSE 实时强制断流 (DEV-04, DEV-10, PAIR-16)**
  - *前置条件*：设备 A 与设备 B 均已配对，设备 A 与设备 B 分别建立活动 SSE 连接（`GET /api/v3/events`）。
  - *操作*：管理端（Loopback）发起 `DELETE /api/v3/admin/devices/{deviceA_id}`。
  - *期望*：设备 A 的持久化记录被移除；设备 A 的当前活动 SSE 连接被服务端立即强行 Close 中断；设备 B 的 SSE 连接保持完好不受影响；设备 A 再次发起控制请求返回 401。
- **`HOST-06`：单条全局多路复用 SSE 事件流与 Revision 单调性 (MEDIA-11, MEDIA-12, D-001)**
  - *前置条件*：客户端连接 `GET /api/v3/events`。
  - *操作*：某插件主动调用 `hostContext.PublishState(...)` 触发 3 次状态更新。
  - *期望*：客户端在 SSE 管道依次接收到 3 个 `event: state.changed` 事件，其数据中包含递增的全局 `revision`（如 $r_1 < r_2 < r_3$），无状态回退或断序。
- **`HOST-07`：命令同步等待完成与客户端断开不中断 (CMD-01, D-001, RISK-01)**
  - *前置条件*：加载一个耗时约 500ms 的命令。
  - *操作*：客户端发起 `POST /api/v3/commands/{pluginId}/{commandId}`，但在发送后 50ms 客户端主动强行中断断开 HTTP 连接。
  - *期望*：服务端不受客户端连接中断影响，传递给插件的 `CancellationToken` 未被触发取消，命令在后台继续完整执行完成并落盘。
- **`HOST-08`：命令参数 Schema 校验拦截与防并发重入 (CMD-02, D-001)**
  - *前置条件*：命令声明了参数 JSON Schema（如要求 `volume: integer [0, 100]`），且声明 `allowConcurrent: false`。
  - *操作与期望*：
    1. 传入非法参数（如 `{"volume": 150}`）：直接返回 HTTP 400 Bad Request，不调用插件内部方法。
    2. 当第一个耗时命令正在执行时，同一插件发起第二个命令调用：直接返回拒绝并发错误，确保顺序执行。
- **`HOST-09`：跨插件命令调用总线 (D-001, D-004)**
  - *前置条件*：插件 A 与插件 B 均已启用。
  - *操作*：插件 A 在其 `ExecuteAsync` 内部调用 `hostContext.InvokeCommandAsync("pluginB", "actionB", args)`。
  - *期望*：宿主成功路由至插件 B，校验参数并执行，插件 A 收到插件 B 返回的真实 `CommandResult`。
- **`HOST-10`：内置插件与用户插件双目录扫描加载 (S-002 T19, D-002)**
  - *前置条件*：程序目录 `bundled-plugins` 包含官方插件，用户目录 `%LocalAppData%\EzWinCommand\plugins` 存在同 ID 覆盖插件。
  - *操作*：宿主启动执行 `DiscoverPlugins()`。
  - *期望*：优先加载用户目录的同 ID 版本；未覆盖的官方插件正常从 `bundled-plugins` 加载；以 `test.` 开头的测试插件严禁混入正式扫描列表。
- **`HOST-11`：插件动态启停与目录变更 SSE 广播 (PLUG-07, D-002)**
  - *前置条件*：客户端监听 SSE 流。
  - *操作*：管理端调用 `POST /api/v3/admin/plugins/{id}/disable`。
  - *期望*：插件 `StopAsync` 被调用，释放句柄；`/api/v3/catalog` 中该插件标记为已禁用；SSE 广播 `catalog.changed` 事件通知双端客户端刷新。

---

### 域 2：Official Plugins 官方插件业务行为

涵盖 `AUDIO-*`, `MEDIA-*`, `OLED-*`, `LAUNCH-*`, `ESPORTS-*`, `D-004`, `S-002`。  
**公共接缝**：实现 `IPlugin` 接口的 5 个官方插件类本身及其命令入口 `ExecuteAsync`。  
**外部替身**：隔离 Windows Core Audio COM 接口、WinRT GSMTC 接口、Win32 显示器电源与 Raw Input 键盘钩子、进程启动器。

```text
Plugins 测试公共接缝：
[Test Runner]
       │ ExecuteAsync(cmdId, argsJson, ct) / Describe() / InitializeAsync()
       ▼
[Official Plugin Instance (e.g. EsportsModePlugin)]
       │
       ├── State Publishing ──> [TestPluginHostContext] (记录 PublishState 与 Resources)
       ├── Cross Plugin Call ──> [TestPluginHostContext.InvokeCommandAsync]
       │
       ▼
[Internal Backend Seam 替身] (如 IAudioDeviceBackend, IMediaSessionBackend, IOledScreenSaverBackend)
```

#### 契约清单

- **`PLUG-AUDIO-01`：主音量范围校验与设置 (AUDIO-01, AUDIO-02, D-004)**
  - *前置条件*：注入 `IAudioDeviceBackend` 替身。
  - *操作与期望*：
    1. 调用 `set_master_volume` 传入 `{"volume": 75}`：后端收到音量设置 75，插件状态更新 `volume: 75`。
    2. 传入 `{"volume": -1}` 或 `{"volume": 101}`：返回失败 `CommandResult.Fail`，后端不被调用。
- **`PLUG-AUDIO-02`：默认音频端点切换与角色语义 (AUDIO-09, AUDIO-10, AUDIO-14)**
  - *前置条件*：后端枚举出端点 `endpoint_1 (Speakers)` 与 `endpoint_2 (Headphones)`。
  - *操作与期望*：
    1. 调用 `set_default_output` 传入 `{"endpointId": "endpoint_2"}`：后端切换默认输出为 `endpoint_2`，角色覆盖 Console 与 Multimedia。
    2. 传入不存在的 `{"endpointId": "invalid_id"}`：返回失败，不更改原默认端点。
- **`PLUG-MEDIA-01`：无媒体会话空状态与占位图标 (MEDIA-03, MEDIA-10, S-002 T27)**
  - *前置条件*：底层媒体后端无任何活跃播放器会话。
  - *操作*：插件初始化并发布初始状态。
  - *期望*：发布的 State 中 `title == "当前无媒体播放"`，`status == "Stopped"`，`playPauseIcon == "play"`；UI 描述中 Image 节点带有默认 `icon: "music"`。
- **`PLUG-MEDIA-02`：媒体播控指令与状态联动 (MEDIA-04 ~ MEDIA-06)**
  - *前置条件*：当前有播放中媒体。
  - *操作与期望*：
    1. 执行 `play_pause`：后端触发切换，发布的 State 中播放状态在 `Playing` 与 `Paused` 间切换，`playPauseIcon` 同步更新为 `pause` 或 `play`。
    2. 执行 `next` / `previous`（兼容切歌命令）：后端相应切换方法被调用一次。
- **`PLUG-OLED-01`：护屏启动状态机与倒计时推进 (OLED-01 ~ OLED-04, S-002 T28)**
  - *前置条件*：注入 `IOledScreenSaverBackend` 替身。
  - *操作*：执行命令 `start_protection`。
  - *期望*：命令在毫秒级返回成功（不阻塞等待关屏）；插件状态进入 `Active`，初始倒计时设为 5 秒，后端置顶浮窗被创建；时钟前进 5 秒后，后端收到关屏调用。
- **`PLUG-OLED-02`：屏幕亮起再保护循环与严格键盘退出 (OLED-05 ~ OLED-10, RISK-04)**
  - *前置条件*：处于已关屏状态。
  - *操作与期望*：
    1. 后端上报显示器亮起事件（GUID_MONITOR_POWER_ON）：状态机进入 60 秒再保护倒计时。
    2. 触发鼠标移动或鼠标点击事件：状态机保持运行，不得退出护屏。
    3. 触发任意键盘按键（Key Down）或浮窗取消按钮：状态机立即彻底终止，清理所有资源，恢复 `Idle` 状态。
- **`PLUG-LAUNCH-01`：白名单应用启动与非法路径拦截 (GAME-06, GAME-12, S-001)**
  - *前置条件*：配置白名单包含 `notepad`，不包含 `cmd.exe`。
  - *操作与期望*：
    1. 执行 `launch_app` 传入 `{"entryId": "notepad"}`：后端进程启动器被调用，返回成功。
    2. 执行 `launch_app` 传入非法 `{"entryId": "malicious_tool"}` 或直接传入任意 `executablePath`：命令直接拦截返回失败。
- **`PLUG-ESPORTS-01`：进电竞复合长任务严格编排顺序与首错停止 (GAME-01 ~ GAME-10, D-004)**
  - *前置条件*：复合插件通过 `hostContext.InvokeCommandAsync` 联动。配置了耳机端点、YY 房间 `12345`。
  - *操作*：执行 `enter_esports`。
  - *期望*：依次按序调用：
    1. `ezwin.audio-device` -> `set_default_output` (耳机)
    2. `ezwin.application-launcher` -> `launch_uri` (`yy://...`)
    3. `ezwin.application-launcher` -> `launch` (CS2)  
    若第 1 步切音频失败，整条流水线立即停止，第 2、3 步绝对不得调用（Fast-fail）。
- **`PLUG-ESPORTS-02`：退电竞模式与目标设备恢复 (GAME-11 ~ GAME-15)**
  - *前置条件*：配置了音箱端点。
  - *操作*：执行 `exit_esports`。
  - *期望*：按序结束游戏与语音进程，并调用音频插件切换至目标音箱输出端点。

---

### 域 3：Desktop Client 桌面管理端

涵盖桌面端控制面板、配对设备管理、插件管理与动态 Schema 表单、系统设置、跨进程端点与生命周期（`S-001`, `S-002`, `14`, `16`, `17`, `20`~`25`）。  
**公共接缝**：`DesktopUiControlFactory` 渲染方法与四大视图模型（`ControlDashboardViewModel`, `DevicePairingViewModel`, `PluginManagementViewModel`, `MainWindowViewModel`）。  
**外部替身**：隔离与 Host 实际通信的 HTTP Client 与 SSE 事件流通道（使用伪造的数据流驱动）。

```text
Desktop 测试公共接缝：
[Fake SSE Stream / Fake Host Api]
       │
       ▼
[MainWindowViewModel] ── (分发至各子 ViewModel)
       │
       ├── [ControlDashboardViewModel] ──> [DesktopUiControlFactory] ──> (断言 WinUI 3 UIElement 树与属性)
       ├── [DevicePairingViewModel] ── (断言配对码卡片、倒计时与设备列表)
       └── [PluginManagementViewModel] ── (断言插件启停与配置模板)
```

#### 契约清单

- **`DESK-01`：非阻塞启动与后台探活拉起 (S-002 T20)**
  - *前置条件*：桌面端启动，宿主服务未在线。
  - *操作*：调用 `MainWindowViewModel.InitializeAsync()`。
  - *期望*：主窗口立即呈现，连接状态显示为“连接中”，后台探活器触发 `HostProcessSupervisor` 尝试拉起后台 Host，不阻塞 UI 线程。
- **`DESK-02`：实时配对码卡片毫秒级呈现 (S-002 T23, WEB-02)**
  - *前置条件*：用户停留在“设备配对”管理视图。
  - *操作*：全局 SSE 流推送事件 `pairing.code_generated`（携带 `code: "8921"`, `expiresIn: 300`）。
  - *期望*：`DevicePairingViewModel` 立即更新属性，界面上呈现高亮 4 位大号数字卡片 `"8921"` 并启动倒计时。
- **`DESK-03`：命令执行失败错误横幅显式反馈 (S-002 T21, RISK-03)**
  - *前置条件*：控制面板渲染了一个命令按钮。
  - *操作*：用户点击按钮触发命令，服务端返回 `CommandResult.Fail("设备忙，无法切换")`。
  - *期望*：ViewModel 绝不静默吞掉该错误，面板顶部的 `ErrorMessage` 立即更新为该失败原因，错误提示横幅设为可见状态。
- **`DESK-04`：11 声明式组件保真度与动态 $state 图标切换 (S-002 T24, T25, D-003)**
  - *前置条件*：媒体插件 UI 描述中包含 `{ "type": "Button", "icon": "$state.playPauseIcon", "command": "play_pause" }`。
  - *操作与期望*：
    1. 传入 State `playPauseIcon == "play"`：按钮展示播放符号 `▶` (`\uE768`)。
    2. SSE 推送新 State `playPauseIcon == "pause"`：按钮图标毫秒级原地切换为暂停符号 `⏸` (`\uE769`)。
- **`DESK-05`：滑块控件数值与单位实时格式化布局 (S-002 T25)**
  - *前置条件*：输入 `SliderNode` 配置 `label: "主音量", unit: "%", min: 0, max: 100`，当前值 65。
  - *操作*：通过 `DesktopUiControlFactory` 构造控件模型。
  - *期望*：生成的控件模型包含标签文本 `"主音量"`，右侧包含格式化数值文本 `"65%"`。
- **`DESK-06`：下拉框单选动态选项数据绑定 (S-002 T25, D-003)**
  - *前置条件*：`SelectNode` 绑定 `$state.outputDevices`，State 包含 `[{id: "d1", name: "扬声器"}, {id: "d2", name: "耳机"}]`。
  - *操作*：通过工厂解析构建。
  - *期望*：生成的下拉框选项列表包含 2 个条目，正确展示名称 `"扬声器"` 与 `"耳机"`。

---

### 域 4：Mobile Client 移动控制端

涵盖局域网发现与 IP 漂移、配对交互全约束、会话保持/手动断开/吊销终止态、XHR SSE 流与断线退避、前后台恢复与下拉刷新、声明式控件交互与回滚（`NET-*`, `PAIR-*`, `DEV-*`, `APP-*`, `D-003`, `S-001`, `S-002`）。  
**公共接缝**：`ConnectionController`, `ControlDashboardController`, `DeviceManagementController`, 以及 `declarativeUiEngine.ts`。  
**外部替身**：隔离原生 mDNS 广播底层、原生 Keystore 存储适配器、网络 Fetch/XHR。

```text
Mobile 测试公共接缝：
[UI Screens / Gestures]
       │
       ▼
[ConnectionController / ControlDashboardController]
       │
       ├── State Machine & Actions ──> [EzWinApiClient & XhrSseClient] ──> (断言请求 Payload)
       ├── Session Management ──> [SessionStore] ──> (断言 Keystore 存储)
       └── UI Tree Resolution ──> [declarativeUiEngine] ──> (断言渲染组件与事件回调)
```

#### 契约清单

- **`MOB-01`：mDNS 局域网发现与 Identity 核验闭环 (NET-04, NET-08, APP-02)**
  - *前置条件*：mDNS 发现收到广播，服务名 `EzWin-Desktop`，IP `192.168.1.50`，端口 `8080`。
  - *操作*：发现客户端处理该广播。
  - *期望*：必须主动向 `http://192.168.1.50:8080/api/v3/identity` 发起 HTTP 请求核验真实 `serverId`；仅当核验通过后，才将电脑放入可连接列表。不得仅凭广播名轻信未核验的远端。
- **`MOB-02`：IP 动态漂移无缝更新 (NET-14, APP-06)**
  - *前置条件*：本地已保存 Server `UUID_1`，地址为 `192.168.1.50:8080`。
  - *操作*：电脑 IP 变更为 `192.168.1.66:8080`，手机端再次扫描核验到相同的 `UUID_1`。
  - *期望*：本地会话记录自动无缝将目标连接地址更新为 `192.168.1.66:8080`，后续连接与重试均使用新地址。
- **`MOB-03`：配对弹窗 4 位码输入与重复提交防护 (PAIR-04, APP-04)**
  - *前置条件*：打开配对弹窗。
  - *操作与期望*：
    1. 输入 `"12"` 或 `"123a"`：提交按钮保持禁用（严格限制 4 位纯数字）。
    2. 输入完整 4 位数字 `"1234"`：提交按钮激活；点击后立即进入 Loading 防重态，防止多次快速点击导致重复提交。
    3. 配对失败返回后恢复可编辑状态，允许修改重新提交。
- **`MOB-04`：凭据加密保存前不得进入控制页 (PAIR-12, APP-19)**
  - *前置条件*：配对成功收到服务端签发的 `deviceKey`。
  - *操作*：写入本地加密存储（Keystore）。
  - *期望*：若写入失败，绝对不能进入控制遥控面板，必须回退到可诊断的错误状态；只有当凭据成功持久化并回读核验通过后，才跳转至控制页面。
- **`MOB-05`：授权失效 (401) 复核身份与进入终止态 (DEV-12, DEV-14, APP-13)**
  - *前置条件*：在控制页面操作时收到 HTTP 401 报错。
  - *操作*：客户端错误处理逻辑介入。
  - *期望*：向目标 Server 发起 `GET /api/v3/identity` 复核：
    - 若仍是同一 `serverId`：确认凭据已被电脑端吊销，立即清空本地该 Server 会话，停止重连循环，界面切换至“授权已失效”终止态，提供返回主页按钮；
    - 若连接不上或身份变化：视为暂时性网络异常，保留原凭据记录，不误删凭据。
- **`MOB-06`：XHR SSE 断线退避重连与 Revision 快照补偿 (MEDIA-15, S-001, S-002)**
  - *前置条件*：SSE 事件流中断。
  - *操作*：客户端进入重连逻辑。
  - *期望*：采用有上限的指数退避策略重连；重连成功重新建立 SSE 连接后，必须**首先发起一次 `GET /api/v3/state` 拉取全量最新快照**并校准 `revision`，随后再按序消费增量事件，防止断线期间丢失事件导致状态不同步。
- **`MOB-07`：前后台生命周期事件协调 (APP-15)**
  - *前置条件*：App 处于控制页面。
  - *操作与期望*：
    1. 切换至系统后台：立即暂停 SSE 长连接与后台轮询，释放手机网络与电池消耗；
    2. 切回系统前台：自动复用已存有效凭据无缝重新建连，拉取最新快照恢复控制界面。
- **`MOB-08`：滑块控件跟手预览、100ms 节流与失败回滚 (AUDIO-03 ~ AUDIO-06, D-003)**
  - *前置条件*：当前音量值为 50。
  - *操作与期望*：
    1. 手指连续拖动滑块从 50 滑动到 80：界面音量数值即时跟随手指显示 80（跟手预览）；
    2. 高频手势事件在客户端内部合并节流，以 ~100ms 最小间隔向服务端发出最终目标命令；
    3. 拖动期间外部推过来的 SSE 状态事件被抑制，不打断用户拖动手势；
    4. 若最终服务端返回命令执行失败：滑块自动平滑回滚至上一次确认的有效值 50。
- **`MOB-09`：声明式表单带 field 输入组合打包提交 (D-003)**
  - *前置条件*：同一个容器内包含 `<Input field="roomId" defaultValue="12345" />` 与 `<Button command="join_room" />`。
  - *操作*：用户点击提交按钮。
  - *期望*：引擎自动收集该容器内所有声明了 `field` 的控件当前值，打包为 JSON 对象 `{"roomId": "12345"}` 作为 `args` 提交给 `join_room` 命令。

---

## 第五部分：当前代码库原始需求符合度差距账本（Confirmed Conformance Gaps）

经过原始权威需求文档（`docs/feature-inventory.md`、`docs/architecture.md`、`S-001`、`S-002`、`D-001`~`D-004`）逐行交叉核验，排除 4 项因二级归纳笔误导致的伪报后，确证以下 **10 项真实需求/规范符合度差距（Confirmed Conformance Gaps）**。  
**当前状态：10 项差距已全部完成端到端修复与常态化契约守卫测试闭环（All Resolved）**。

### 1. Host 核心宿主域（2 项）
- **GAP-HOST-01（严重等级：HIGH）**：**【已修复闭环】**
  - **现象**：已配对局域网客户端携带合法 Bearer Token 调用 `DELETE /api/v3/devices/{deviceId}` 可越权删除其他设备。
  - **原始权威出处**：`docs/feature-inventory.md:89-101` (`DEV-04`, `DEV-16`)，`architecture.md:154`，Ticket 04:11。
  - **代码缺陷位置**：`src/EzWin.Host/Api/ApiEndpoints.cs`。
  - **生产修复摘要**：在 `MapDeviceEndpoints` 中引入严格的权限边界校验：仅 Localhost/Loopback 本地管理端允许删除/重命名任意设备；远程 LAN Bearer Token 调用若尝试操作非本人 `CurrentDeviceId` 的设备，一律严格阻断并返回 `403 Forbidden`。
  - **常态化守卫测试**：`LanAuthAndSecurityBoundaryTests.RemoteBearerToken_CannotRevokeOrRenameOtherDevices_Returns403`。
- **GAP-HOST-02（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：禁用插件后执行命令返回 404（`PLUGIN_NOT_FOUND`）而非 400（`PLUGIN_DISABLED`）。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/D-001-host-plugin-contract.md:24,49`，`BEHAVIOR-SPEC.md:153`。
  - **代码缺陷位置**：`src/EzWin.Host/Execution/CommandDispatcher.cs` 与 `src/EzWin.Host/Api/ApiEndpoints.cs`。
  - **生产修复摘要**：优化 `CommandDispatcher` 与 API 端点错误映射逻辑：区分插件未安装（`PLUGIN_NOT_FOUND` -> 404）与插件已安装但被禁用（`PLUGIN_DISABLED` -> 400 Bad Request），确保错误码与 HTTP 状态码完全契合契约规范。
  - **常态化守卫测试**：`PluginLifecycleAndPackageScanTests.ExecuteCommand_WhenPluginDisabled_Returns400_PluginDisabled`。

### 2. Plugins 官方插件域（3 项）
- **GAP-PLUG-01（严重等级：LOW）**：**【已修复闭环】**
  - **现象**：音频后端连续上报完全相同的音量/静音状态时，插件未做状态去重直接重复 `PublishState`。
  - **原始权威出处**：`docs/feature-inventory.md:170` (`MEDIA-16`)，`D-001:23,57`。
  - **代码缺陷位置**：`plugins/EzWin.Plugin.AudioDevice/AudioDevicePlugin.cs`。
  - **生产修复摘要**：在 `AudioDevicePlugin` 状态上报管道中维护上次发布的快照状态哈希/指纹；当底层 Core Audio 事件触发但设备、音量与静音状态均未发生有效变化时予以去重过滤，杜绝无效 SSE 事件广播。
  - **常态化守卫测试**：`AudioDevicePluginTests.BackendStateChanged_DuplicateIdenticalState_DoesNotPublishRepeatedly`。
- **GAP-PLUG-02（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：`ezwin.application-launcher` 配置热重载时未对空白可执行路径或重复 entryId 进行过滤拦截。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/12-security-whitelist-and-storage-unification.md:22`，`feature-inventory.md:232` (`GAME-06`)。
  - **代码缺陷位置**：`plugins/EzWin.Plugin.ApplicationLauncher/ApplicationLauncherPlugin.cs`。
  - **生产修复摘要**：在 `OnConfigurationReloadedAsync` 中增加强类型白名单条目校验：跳过空白/纯空白可执行路径条目，并对重复出现的 `entryId` 进行去重过滤，保证白名单集合的唯一性与执行安全性。
  - **常态化守卫测试**：`ApplicationLauncherPluginTests.OnConfigChangedAsync_DuplicateEntryIdsOrBlankPaths_PerSpec_RejectsOrDeduplicatesInvalidEntries`。
- **GAP-PLUG-03（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：`ezwin.esports-mode` 未配置 `exitAudioDevice` 时退出电竞模式直接跳过音频恢复，未现场还原进入前的原默认声卡。
  - **原始权威出处**：`docs/feature-inventory.md:241` (`GAME-15`)，`docs/planning/plugin-platform/tickets/08-plugin-app-launcher-and-esports-mode.md:3`。
  - **代码缺陷位置**：`plugins/EzWin.Plugin.EsportsMode/EsportsModePlugin.cs`。
  - **生产修复摘要**：在进入电竞模式时自动快照并记录当前的系统音频默认端点 ID；退出电竞模式时，若配置中未指定 `exitAudioDevice`，则自动调用 `ezwin.audio-device:set_default_output` 恢复至进入前捕获的现场原始声卡。
  - **常态化守卫测试**：`EsportsModePluginTests.ExitEsports_WhenExitAudioNotConfigured_RestoresOriginalPreEntryDevice`。

### 3. Desktop 桌面管理端（2 项）
- **GAP-DESK-01（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：`StatePathResolver` 缺少条件表达式解析引擎，无法求值 `visibleWhen` / `enabledWhen` 条件。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/D-003-declarative-ui-protocol.md:21,41`。
  - **代码缺陷位置**：`src/EzWin.Desktop/Renderer/StatePathResolver.cs`。
  - **生产修复摘要**：在 `StatePathResolver` 中实现条件表达式词法与语法求值引擎，完整支持 `==`、`!=`、`!` 取反以及 `null` 判断，使得声明式 UI 容器与控件能够根据 `$state` 动态精确计算可见性与可用性。
  - **常态化守卫测试**：`DeclarativeUiAndInteractionContractsTests.ConditionExpressions_VisibleWhenAndEnabledWhen_FullSyntaxEvaluation`。
- **GAP-DESK-02（严重等级：HIGH）**：**【已修复闭环】**
  - **现象**：真实 HTTP JSON 反序列化后，`ConvertNode` 将 `node.Value` 尝试转为 string 失败（类型为 `JsonElement`），导致 `Slider`/`Switch`/`Select` 初始 `$state` 绑定失效，滑块等控件初始值为 0。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/D-003-declarative-ui-protocol.md:45-47`，`S-002:46`。
  - **代码缺陷位置**：`src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs`。
  - **生产修复摘要**：在 `DeclarativeUiEngine` 中增加 `UnpackValue` 辅助方法，安全识别并拆箱运行时 `JsonElement`（转为 string, double, bool 或 null），确保从 HTTP JSON 反序列化得到的多态 UI 节点能够正确完成数据绑定与初始状态回填。
  - **常态化守卫测试**：`DeclarativeUiAndInteractionContractsTests.JsonDeserializedNodes_WithJsonElementValue_CorrectlyUnpacksAndBindsState`。

### 4. Mobile 移动控制端（3 项）
- **GAP-MOB-01（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：移动端声明式渲染器未实现 `visibleWhen` 属性求值与条件显隐。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/D-003-declarative-ui-protocol.md:21`。
  - **代码缺陷位置**：`mobile/src/renderer/declarativeUiEngine.ts` 与 `mobile/src/components/DeclarativeElementView.tsx`。
  - **生产修复摘要**：在 `declarativeUiEngine.ts` 中实现 `evaluateCondition` 条件表达式解析器，并在 `BaseElementModel` 及所有控件模型中注入 `isVisible` 计算逻辑；`DeclarativeElementView` 统一响应 `isVisible` 进行条件显隐渲染。
  - **常态化守卫测试**：`mobile/tests/declarativeUiAndControls.test.ts` 中的 `[GAP-MOB-01] DeclarativeUiEngine lacks visibleWhen conditional visibility evaluation`。
- **GAP-MOB-02（严重等级：MEDIUM）**：**【已修复闭环】**
  - **现象**：移动端声明式渲染器未实现 `enabledWhen` 属性求值与条件禁用。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/D-003-declarative-ui-protocol.md:21`。
  - **代码缺陷位置**：`mobile/src/renderer/declarativeUiEngine.ts` 与 `mobile/src/components/DeclarativeElementView.tsx`。
  - **生产修复摘要**：在 `declarativeUiEngine.ts` 中针对带有交互能力的控件模型（`ButtonElementModel`、`SliderElementModel` 等）绑定 `isEnabled` 计算逻辑，并在 `updateState` 时动态重新求值，严格禁用未满足条件的交互控件。
  - **常态化守卫测试**：`mobile/tests/declarativeUiAndControls.test.ts` 中的 `[GAP-MOB-02] DeclarativeUiEngine lacks enabledWhen conditional enabled state evaluation`。
- **GAP-MOB-03（严重等级：HIGH）**：**【已修复闭环】**
  - **现象**：`ConnectionRepository` 的 SSE 消息监听仅匹配 `state_changed`，忽略了 `S-002` 与 `BEHAVIOR-SPEC.md` 标准点分命名 `state.changed` 事件。
  - **原始权威出处**：`docs/planning/plugin-platform/tickets/S-002-runtime-completeness-and-e2e-polish-spec.md:46,89`，`Ticket 22:5,12`。
  - **代码缺陷位置**：`mobile/src/state/connectionRepository.ts`。
  - **生产修复摘要**：在 `ConnectionRepository` SSE 订阅监听逻辑中，将事件匹配从单一 `eventType === "state_changed"` 扩展为兼容 `eventType === "state_changed" || eventType === "state.changed"`，确保服务端规范事件无缝触发移动端状态增量更新。
  - **常态化守卫测试**：`mobile/tests/sseStreamAndReconnection.test.ts` 中的 `SseEventStream handles both state_changed and state.changed standard event names`。
