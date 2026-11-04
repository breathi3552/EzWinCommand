# EzWinCommand

插件驱动的局域网 Windows 自动化与远端控制平台。

## 架构概览

- **服务端内核（`src/EzWin.Host`）**：基于 .NET 8+ 的用户会话常驻后台进程（含轻量系统托盘），负责插件隔离加载（`AssemblyLoadContext`）、全局状态缓存与单条 SSE 实时广播、统一命令调度、局域网 mDNS 发现及设备配对鉴权。
- **插件体系（`plugins/*`）**：仅依赖极薄的 `EzWin.PluginAbstractions` 契约库，支持放入目录自动发现加载、独立启停、配置热更新与跨插件能力调用（`InvokeCommandAsync`）。
  - 首批内置插件：`MediaPlayback`（媒体播放控制）、`AudioDevice`（音量与音频设备）、`OledScreenSaver`（OLED 循环护屏）、`ApplicationLauncher`（应用启动与进程控制）、`EsportsMode`（电竞模式）。
- **桌面管理端（`src/EzWin.Desktop`）**：按需启动的独立 WinUI 3 进程（关闭窗口即退出进程，后台零 UI 内存占用），负责插件管理、本机配置、4 位配对码审批及桌面快捷控制。
- **Android 客户端（`mobile/`）**：基于 React Native + Expo（Development Build），内置 11 个通用声明式 UI 组件（`Section / Row / Column` + `Text / Image / Progress / Button / Input / Switch / Select / Slider`），根据插件描述动态生成控制界面，新增插件无需重新打包 App。

## 仓库目录结构

```text
EzWinCommand/
├── src/                               # 平台核心底座 (PluginAbstractions, Protocol, Host, Desktop)
├── plugins/                           # 独立插件项目 (MediaPlayback, AudioDevice, OledScreenSaver, ...)
├── mobile/                            # Android 客户端 (React Native + Expo)
├── tests/                             # .NET 单元与契约测试
├── artifacts/                         # 本地编译输出与开发期插件挂载目录 (Git 忽略)
└── docs/                              # 架构规格与规划文档
```

## 核心文档

- [平台完整架构规格](docs/architecture.md)
- [架构决策地图与工单归档](docs/planning/plugin-platform/map.md)
- [功能与迁移基线清单](docs/feature-inventory.md)

## 许可证

[MIT](LICENSE)
