# 12 — [P0] 应用启动严格白名单收敛与宿主存储路径/原子写统一

- **类型：** Implementation Ticket (Code Review Remediation — P0)
- **角色标签：** `status:done`, `area:security-and-storage`
- **状态：** done
- **依赖：** 03, 04, 08

## 1. 背景与问题定义

双轴代码审查发现两项最高优先级（P0）的安全与运行时稳定性问题：

1. **应用启动插件绕过白名单（Spec 审查发现 #2）**：
   - `plugins/EzWin.Plugin.ApplicationLauncher/ApplicationLauncherPlugin.cs` 的 `launch_app` 命令除支持白名单 `entryId` 外，还允许调用方直接传入任意 `executablePath`。这导致任何已配对客户端均可远程启动任意未授权程序，违背了 `S-001 §实现决策 1` 与 `§用户故事 10` 的受控白名单模型。
   - 之所以开放该参数，是因为 `EsportsModePlugin` 在阶段 4 启动游戏时向 `launch_app` 传递了 `executablePath = _config.SteamPath`。
2. **宿主默认存储路径分裂与原子写入重复（Standards 审查违规 #1 & 异味 #1）**：
   - `PluginManager` 在未显式配置 `DataDirectory` 时默认回退至 `%LocalAppData%\EzWinCommand\data`；而 `DeviceStore` 与 `ServerIdentityStore` 回退至 `Directory.GetCurrentDirectory()\data\state`。当宿主通过开机自启（工作目录为 `System32`）或从其他目录拉起时，状态与配置会分裂到不同目录甚至因权限不足失败。
   - `DeviceStore`、`ServerIdentityStore` 与 `PluginManager` 各自重复实现了临时文件原子写入逻辑。

## 2. 规范与设计方案

### 2.1 `ezwin.application-launcher` 严格白名单机制与 `ezwin.esports-mode` 协同
1. **移除外部裸路径启动**：
   - `ApplicationLauncherPlugin` 的 `launch_app` 命令 Schema 与实现移除 `executablePath` 参数，强制要求传入非空 `entryId`。若传入未在配置白名单（`_config.Entries`）中注册的 `entryId`，或缺少 `entryId`，一律返回失败（`ENTRY_NOT_FOUND` 或 `INVALID_ARGUMENTS`）。
2. **默认内置白名单条目与配置扩展**：
   - `LauncherConfig` 默认内置 `steam` 白名单条目（`Id = "steam"`），管理员可在 `data/config/ezwin.application-launcher.json` 中配置或覆盖 `steam` 及其他应用条目的 `ExecutablePath`。
3. **`EsportsModePlugin` 走白名单条目或 `steam://` URI**：
   - `EsportsModeConfig` 使用 `SteamEntryId`（默认 `"steam"`），在 `enter_esports` 阶段 4 调用 `ezwin.application-launcher` 的 `launch_app` 时传递 `{ entryId = _config.SteamEntryId, arguments = steamArgs, waitForProcessName = _config.GameProcessName, timeoutMs = 15000 }`（保持对配置项的校验与阶段错误码 `launch_game` 完全兼容）。

### 2.2 统一 `HostStoragePaths` 与 `AtomicFileWriter`
1. 新建 `src/EzWin.Host/Storage/HostStoragePaths.cs`：
   - 统一解析 `DataDirectory`（若 `PluginOptions.DataDirectory` 未指定，则统一使用 `%LocalAppData%\EzWinCommand\data`）。
   - 统一解析 `StateDirectory`（若 `AuthOptions.StateDirectory` 未指定，则统一使用 `Path.Combine(DataDirectory, "state")`）。
   - 统一解析 `ConfigDirectory`（`Path.Combine(DataDirectory, "config")`）与 `PluginsDirectory`（若 `PluginOptions.Directory` 未指定，则统一使用 `%LocalAppData%\EzWinCommand\plugins`）。
2. 新建 `src/EzWin.Host/Storage/AtomicFileWriter.cs`：
   - 提供带目录自动创建与文件锁短暂冲突重试（最多 10 次退避）的 `AtomicFileWriter.WriteAllText(string filePath, string content)`。
   - `PluginManager`、`DeviceStore`、`ServerIdentityStore` 统一调用 `HostStoragePaths` 与 `AtomicFileWriter`，消除所有重复代码。

## 3. 验收标准（Acceptance Criteria）

- [x] `ezwin.application-launcher` 的 `launch_app` 拒绝未提供 `entryId`（如仅传 `executablePath`）或不在白名单中的请求，并有专门的负向安全测试覆盖。
- [x] `ezwin.esports-mode` 通过白名单 `entryId` 协同 `ezwin.application-launcher` 完成游戏启动，所有电竞模式单元与集成测试通过。
- [x] 在未显式传入 `DataDirectory` 与 `StateDirectory` 时，`PluginManager`、`DeviceStore`、`ServerIdentityStore` 100% 指向相同的 `%LocalAppData%\EzWinCommand\data` 根路径，并有单元测试验证。
- [x] `DeviceStore`、`ServerIdentityStore`、`PluginManager` 全部复用 `AtomicFileWriter`，无重复原子写入实现。
