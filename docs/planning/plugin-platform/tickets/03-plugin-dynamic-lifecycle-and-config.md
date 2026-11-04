# 03 — 插件动态生命周期与本机配置持久化管理

**要实现的行为：** 运行期将新插件文件夹放入 `plugins/` 目录或通过本机管理接口导入 `.ezplugin` 压缩包时，服务端零重启实时加载并通过 SSE 通知客户端刷出新插件；支持运行期零重启启用/禁用插件（调用 `StopAsync` 释放系统监听资源并从可用列表隐藏）、独立读写与热更新插件配置（落盘至 `data/config/<plugin-id>.json`，与插件代码分离），以及通过 `.staging` / `.pending-delete` 标记配合后台宿主自重启完成插件更新与物理卸载。

**前置依赖：** 01 — 插件契约与宿主最小加载及命令执行闭环；02 — 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管

**状态：** ready-for-agent

- [ ] 运行期监控 `plugins/` 目录新增或通过本机管理接口上传导入 `.ezplugin`（zip）包时，零重启完成清单校验、加载初始化，并通过 SSE 推送目录更新事件。
- [ ] 本机管理接口支持启用/禁用指定插件：禁用时调用 `StopAsync` 释放资源并从公开 `/api/v3/catalog` 与命令路由中移除，启用状态原子持久化至 `data/config/host.json`。
- [ ] 插件配置独立持久化至 `data/config/<plugin-id>.json`（原子写替换）；通过管理接口更新配置时校验 `ConfigSchema` 并调用插件 `OnConfigChangedAsync` 实时热生效。
- [ ] 更新或卸载已加载插件时写入 `.staging` 或 `.pending-delete` 标记；服务端启动扫描阶段在加载任何 DLL 前自动完成目录替换与物理删除，且完整保留 `data/config/<plugin-id>.json` 中的用户配置。
- [ ] 通过自动化测试验证运行期动态新装、启停切换、配置热更新及启动前 Staging 替换/删除闭环。
