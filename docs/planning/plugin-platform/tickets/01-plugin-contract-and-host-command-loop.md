# 01 — 插件契约与宿主最小加载及命令执行闭环

**要实现的行为：** 建立解决方案骨架与插件抽象契约（含 11 个通用声明式 UI 组件模型及编译后自动投递规则）；启动核心服务端后自动扫描并隔离加载插件目录中的插件包，通过 `GET /api/v3/catalog` 返回可用插件与界面描述目录，并通过 `POST /api/v3/commands/{pluginId}/{commandId}` 完成参数 Schema 校验、服务端独立超时保护、跨插件 `InvokeCommandAsync` 调用，等待插件执行完毕后直接返回最终结果。

**前置依赖：** 无——可以立即开始

**状态：** in_progress

- [ ] 建立仓库根级构建配置与解决方案骨架（包含 `EzWin.PluginAbstractions`、`EzWin.Protocol`、`EzWin.Host` 与 `EzWin.Host.Tests`）。
- [ ] 插件抽象契约完整定义插件四要素（静态清单、`PluginDescriptor`、生命周期方法、统一异步 `ExecuteAsync`）、宿主回调上下文（`IPluginHostContext`）以及 11 个通用声明式 UI 组件节点模型（`Section`、`Row`、`Column`、`Text`、`Image`、`Progress`、`Button`、`Input`、`Switch`、`Select`、`Slider`）。
- [ ] 服务端通过独立 `AssemblyLoadContext` 扫描并加载插件目录中的插件包，`GET /api/v3/catalog` 返回所有已就绪插件的命令与界面描述。
- [ ] `POST /api/v3/commands/{pluginId}/{commandId}` 校验入参 JSON Schema，等待插件 `ExecuteAsync` 执行完成后直接返回最终结果；服务端取消令牌绑定命令超时与宿主退出，客户端提前断开 HTTP 连接不会中断正在执行的命令。
- [ ] 插件可通过 `IPluginHostContext.InvokeCommandAsync` 跨插件调用其他已启用插件的命令并获得结果。
- [ ] 通过服务端 HTTP 协议入口的集成测试覆盖插件加载、目录查询、参数校验、客户端断连继续完成及跨插件调用。
