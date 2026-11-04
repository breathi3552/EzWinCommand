---
id: D-001
type: Grilling
mode: HITL
status: done
labels: []
parent: ../map.md
---

# D-001：服务端与插件的交互契约（Host ↔ Plugin Contract）

## 核心问题

服务端（`Core Host`）不写死任何具体插件的业务逻辑。一个插件加载进服务端后，向服务端提供哪些东西？服务端通过什么机制调用插件、同步状态并支持跨插件协作？

## 最终确立方案

服务端与插件之间只共享极薄的契约库 `EzWinCommand.PluginAbstractions`：

```text
+-----------------------------------------------------------------------+
|                         Core Host (服务端内核)                          |
|  - 缓存各插件最新 State 快照，打上全局递增 Revision 并通过 SSE 推送       |
|  - 路由请求 -> 校验参数 Schema -> 统一调用 ExecuteAsync 直至完成返回     |
|  - 持久化插件 Config JSON 并在修改时通知插件热生效                        |
+-----------------------------------------------------------------------+
           |                                             ^
           | 1. 生命周期 & 命令调用 (Server -> Plugin)     | 2. 宿主能力回调 (Plugin -> Server)
           | - InitializeAsync(hostContext)              | - PublishState(stateObject)
           | - Describe() -> PluginDescriptor            | - GetConfig<T>() / ReportFault
           | - OnConfigChangedAsync(newConfig)           | - RegisterResource(bytes/stream)
           | - ExecuteAsync(cmdId, args, ct)             | - InvokeCommandAsync(otherCmdId, args)
           | - StopAsync()                               | - Logger
           v                                             |
+-----------------------------------------------------------------------+
|                      IPlugin (具体插件实现，如 Audio)                   |
|  - 内部自行封存所需的专用 Win32/COM/WinRT 线程与系统句柄                 |
+-----------------------------------------------------------------------+
```

### 1. 插件向服务端提供的 4 要素
1. **静态包清单（`plugin.json`）**：插件 ID、版本、名称、主程序集文件名、最低宿主契约版本。
2. **能力与界面自描述（`PluginDescriptor`）**：
   - **`Commands`**：支持的动作列表（ID、标题、参数 JSON Schema、超时时间、是否允许并发）。
   - **`StateSchema` & 初始状态**：插件对外暴露的实时状态数据结构。
   - **`ConfigSchema`**：插件所需的本机配置项定义（JSON Schema，由服务端负责校验和持久化）。
   - **`UiDescriptor`**：插件在客户端呈现的卡片与控件绑定描述。
3. **生命周期钩子（`InitializeAsync` / `OnConfigChangedAsync` / `StopAsync`）**：由服务端驱动初始化、配置热更新与资源清理。
4. **统一的命令执行入口（`ExecuteAsync(commandId, argsJson, ct)`）**：异步执行直至动作完成并返回结构化 `CommandResult`。

### 2. 服务端调用与协作的 4 项核心机制
1. **统一的命令完成语义（取消 Instant / LongTask 双档拆分）**：
   - 所有命令统一采用“等待执行完毕后返回最终结果”的单一模型，彻底砍掉 `202 Accepted + task_id 轮询` 的复杂状态机。
   - **服务端独立超时保护**：服务端传给 `ExecuteAsync` 的 `CancellationToken` 绑定命令自身超时（如默认 30s）与宿主退出信号，**不与客户端 HTTP 连接断开绑定**（防止手机点完“进入电竞模式”后息屏导致电脑端执行半途中断）。
   - **命令与持续后台状态分离**：如“启动 OLED 护屏”，命令本身的职责是启动护屏状态机（毫秒级完成并返回成功），后续持续数小时的倒计时与关屏循环属于插件的后台实时 `State`。
2. **状态同步采用“插件主动 Push + 服务端快照缓存”**：
   - 服务端不轮询插件。插件在状态变化时调用 `hostContext.PublishState(newState)`，服务端更新内存快照、分配全局递增 `revision` 并通过单条多路复用 SSE 流广播给所有客户端。
3. **二进制资源托管（`hostContext.RegisterResource`）**：
   - 专辑封面等二进制流注册后生成内容哈希 ID，放入 `State` 中由客户端按 `/api/v3/resources/{hash}` 拉取并缓存。
4. **跨插件调用总线（`hostContext.InvokeCommandAsync`）**：
   - 复合插件（如 `Esports`）通过服务端提供的 `InvokeCommandAsync` 直接调用 `Audio`、`AppControl` 等基础插件能力，插件间零直接引用、零底层代码重复。