---
id: D-002
type: Grilling
mode: HITL
status: done
labels: []
parent: ../map.md
---

# D-002：插件包规范与服务端的动态生命周期管理

## 前置依赖

- [D-001](D-001-host-plugin-contract.md)（已完成）

## 核心问题

服务端如何发现磁盘上的插件包？在运行期“新增插件、启用/禁用、更新、卸载”四个动作中，服务端在内存与文件层面分别如何处理，才能既做到即插即用，又避开 Windows 下 DLL 文件锁与原生 COM/Win32 资源内存热卸载崩溃？

## 最终确立方案

### 1. 插件包标准结构与双安装入口（`2A`）
- 运行目录约定为 `%LocalAppData%\EzWinCommand\plugins\<plugin-id>\`（开发期支持配置附加探测路径）：
```text
plugins/
  └── ezwin.audio/
        ├── plugin.json               # 静态清单：id, version, name, entryAssembly, apiVersion
        ├── EzWin.Plugin.Audio.dll    # 主程序集
        ├── EzWin.Plugin.Audio.deps.json
        └── assets/                   # 图标等静态资源
```
- **双安装入口**：同时支持直接将插件文件夹放入 `plugins/` 目录自动发现，以及在桌面 GUI 选择 `.ezplugin`（zip 格式）压缩包一键导入解压。

### 2. 动态生命周期分层策略（`1A`）
- **新装插件（零重启即插即用）**：服务端通过 `FileSystemWatcher`（带写入完成防抖）或 GUI 导入接口检测到新插件目录就绪后，校验 `plugin.json`，创建独立 `AssemblyLoadContext` 加载并调用 `InitializeAsync`，随即通过 SSE 推送目录更新，客户端界面秒级刷出新插件。
- **启用 / 禁用（零重启即时生效）**：禁用插件时，服务端调用 `plugin.StopAsync()` 停止其后台监听、释放活动句柄，并将其从客户端可用能力目录中隐藏；不在内存中强卸载 DLL。重新启用时再次调用 `InitializeAsync`。
- **更新 / 卸载已加载插件（Staging 标记 + 宿主后台秒级自重启）**：更新或彻底卸载已加载插件时，服务端先将新版本写入 `.staging`（或标记 `.pending-delete`），随后触发 `Core Host` 后台进程秒级自重启，在启动加载任何 DLL 前完成原子目录替换/清理，客户端通过 SSE 自动重连恢复。