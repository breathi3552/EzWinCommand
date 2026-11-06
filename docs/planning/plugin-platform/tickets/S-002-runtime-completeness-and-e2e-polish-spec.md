# S-002 — EzWinCommand 运行期完成度补完、端到端实机接线与声明式 UI 保真规范

- **类型：** Spec
- **角色标签：** `status:ready-for-agent`
- **状态：** done
- **关联决策与规范：** S-001, D-001, D-002, D-003, D-004, ADR-0005, ADR-0006

## 问题说明

尽管平台核心契约与单元测试均已通过，但在用户实际双击启动桌面管理端或后台宿主时，整体完成度存在明显的端到端断链与交互残缺：

1. **宿主真实监听端口与内置插件装配断链**：后台宿主缺少默认监听端口配置，在独立进程启动时回退至本地回环 `5000` 端口且未绑定局域网地址，导致桌面管理端（轮询 `127.0.0.1:8080`）启动时卡顿 10 秒超时，手机端也无法从局域网访问；同时，构建产物中的五大官方插件未自动部署到宿主默认扫描的内置插件目录，导致真实启动后能力目录为空（`{"plugins":[]}`）。
2. **桌面管理端缺失实时事件流订阅与错误可见性**：WinUI 3 桌面管理端未在进程启动阶段校验 Windows App SDK 运行时前置条件与挂载通用控件样式资源，且在主窗口生命周期中未启动 SSE 实时事件流订阅，导致系统音量变化、曲目切换、OLED 护屏倒计时、手机发起配对的 4 位验证码以及设备状态变更均无法实时反映在桌面界面上；此外，视图模型用空 `catch` 块静默吞掉了 UI 控件构建异常与命令执行失败信息，用户点击操作失败时无任何界面反馈。
3. **声明式 UI 桌面渲染器偷工减料**：桌面端控件工厂忽略了按钮与图片的 `Icon` 属性（导致仅配置图标的媒体控制按钮全部显示为 `"Action"`），漏掉了 `Slider`（滑块标题、当前数值与单位 `Unit`）、`Select`（标题 `Label`）、`Input`（标题 `Label`）与 `Progress`（标题与数值文本）的配套布局，卡片视觉粗糙。
4. **官方插件缺少真实运行期空状态与开箱即用默认配置**：媒体播放插件在无活跃播放器时标题与歌手为空白；应用启动器与电竞模式插件在首次启动时无预置示例白名单配置或配置模板引导，且插件管理页仅提供空白 JSON 文本框，用户无法直观完成首次配置。
5. **移动端 Expo 工程缺少完整可启动入口文件**：移动端目录虽具备完整的 TypeScript 业务模块与单元测试，但缺少 Expo CLI 启动所需的入口引导与 Metro/Babel 配置，以及对官方插件动态状态字段（如声卡列表 `{id, name}`、无封面占位图标）的端到端对齐。

## 解决方案

围绕“真实进程可一键拉起、开箱即见 5 张完整官方插件卡片、双端 SSE 秒级同步、每个控件具备完整图标与标签反馈”的目标，对宿主运行期装配、WinUI 3 桌面端实时流与渲染器、五大官方插件空状态/默认配置、以及 Expo 移动端启动入口进行端到端补完，并通过真实 TCP 进程与 UI 渲染契约测试替代原先绕过真实链路的纯 Mock 测试。

## 用户故事

1. 作为 Windows 桌面用户，我希望直接启动 `EzWin.Host` 或 `EzWin.Desktop` 时，宿主默认监听 `0.0.0.0:8080` 并自动加载随包分发的 5 个官方插件（音频设备、媒体播放、OLED 护屏、应用启动器、电竞模式），以便无需手动拷贝插件目录或传参即可开箱使用全部核心能力。
2. 作为 Windows 桌面用户，我希望双击打开 `EzWin.Desktop` 时在 1 秒内立即弹出具有完整 Fluent 控件样式的 WinUI 3 主窗口，后台异步完成宿主探活与自动拉起，并在顶部或底部状态栏清晰显示当前连接状态（连接中 / 已连接 `127.0.0.1:8080` / 重连中），以便不会在启动时遭遇 10 秒黑屏或无响应。
3. 作为 Windows 桌面用户，我希望桌面管理端保持长连接 SSE 事件流订阅（含断线重连与 `revision` 快照补偿），以便当我在电脑任务栏调节音量、切歌、启动 OLED 护屏倒计时或从手机发起配对请求时，桌面端控制面板与设备配对页能毫秒级自动刷新，无需手动点击刷新按钮。
4. 作为 Windows 桌面用户，我希望桌面控制面板上的 11 类通用声明式 UI 组件完整渲染图标（如播放/暂停/上下首符号、护屏图标）、字段标签（`Label`）、滑块实时数值与单位（如 `65%`）、下拉框标签及折叠表单分组，并在命令执行失败时弹出清晰的错误提示条，以便获得直观、完整的桌面操控体验。
5. 作为 Windows 桌面用户，我希望在未开启音乐播放器时，媒体播放卡片优雅展示“当前无媒体播放”与默认音乐占位图标；在首次使用应用启动器与电竞模式时，拥有开箱即用的预置应用白名单（如记事本、计算器、Steam 协议检测）以及插件管理页的一键填充默认配置模板功能，以便无需查阅源码即可使用和修改插件配置。
6. 作为桌面与手机协同用户，我希望在桌面端“设备配对”页面直观看到本机局域网可连接地址列表（如 `http://192.168.x.x:8080`）、当前服务运行状态，并在手机发起配对时立即自动弹出高亮 4 位数字验证码倒计时卡片，以便顺畅完成首次手机配对。
7. 作为 Android 移动端用户，我希望通过 `npx expo start` 直接启动移动端应用，连接到电脑端 `8080` 端口完成配对后，在手机控制面板上完整渲染并操控全部 5 个官方插件卡片（包括声卡下拉选择、音量防抖滑块、媒体控制与封面显示、OLED 护屏触发、白名单应用启动与电竞模式一键联动），以便在移动端获得与桌面端完全一致的自动化控制体验。

## 实现决策

### 1. 宿主真实网络绑定与内置插件双目录发现机制
- **默认监听端口与身份响应对齐**：宿主默认配置绑定 `http://0.0.0.0:8080`（可通过配置文件或环境变量 `EZWIN_PORT` / `Urls` 覆盖）。身份接口 `GET /api/v3/identity` 动态读取宿主当前实际绑定的监听端口（默认 `8080`）及可用局域网 IPv4 地址列表，不再返回 `"port": null`。
- **内置官方插件随包分发与用户插件目录合并扫描**：
  - 构建与发布阶段自动将 5 个官方插件（`ezwin.audio-device`、`ezwin.media-playback`、`ezwin.oled-screen-saver`、`ezwin.application-launcher`、`ezwin.esports-mode`）复制到宿主程序目录下的 `bundled-plugins/<plugin-id>/` 目录（严禁将测试专用 `test.plugin-*` 混入正式内置目录）。
  - 宿主插件扫描器支持“用户数据目录（`%LocalAppData%\EzWinCommand\plugins`）优先 + 程序内置目录（`<AppBase>\bundled-plugins`）回退合并”策略：若同一 `pluginId` 在用户目录存在覆盖安装版本，则优先加载用户目录版本；否则自动加载内置目录中的官方插件。

### 2. WinUI 3 桌面端非阻塞启动与全生命周期 SSE 实时同步
- **WinUI 3 进程初始化与主题资源装配**：
  - 入口点在调用 `Application.Start` 前执行 `XamlCheckProcessRequirements()`，并在 `App.OnLaunched` 中挂载 `XamlControlsResources` 字典与全局未处理异常记录器。
  - 移除 `Main()` 中阻塞 UI 线程的 `EnsureHostRunningAsync().GetAwaiter().GetResult()`，改为立即激活 `MainWindow`，由 `MainWindowViewModel.InitializeAsync()` 在后台异步执行宿主探活/拉起、拉取初始快照并更新主窗口连接状态指示器。
- **桌面端全局 SSE 事件总线接线**：
  - `MainWindowViewModel` 在初始化成功后启动后台长连接循环调用 `IEzWinHostClient.StartEventStreamAsync`，监听并分发以下实时事件至各子视图模型（通过 `DispatcherQueue` 切回 UI 线程）：
    - `state.changed` -> 更新 `ControlDashboardViewModel` 对应插件卡片的状态树（校验 `revision` 单调性，乱序或断线重连时触发 `GetStateAsync` 快照补偿）。
    - `catalog.changed` -> 触发 `ControlDashboardViewModel` 与 `PluginManagementViewModel` 重新拉取目录。
    - `pairing.code_generated` / `pairing.succeeded` / `pairing.failed` / `pairing.locked` / `pairing.expired` -> 实时更新 `DevicePairingViewModel` 的 4 位配对码卡片与状态提示。
    - `device.paired` / `device.updated` / `device.revoked` -> 实时刷新 `DevicePairingViewModel` 的已配对设备列表。
- **移除静默吞异常并建立命令执行反馈通道**：
  - 移除 `ControlDashboardViewModel` 中吞掉控件构建异常的空 `catch`；视图模型仅负责构建与维护跨线程安全的 `UiElementModel` 树，真实 `UIElement` 控件树由 `ControlDashboardView` 在 WinUI 3 UI 线程上调用 `DesktopUiControlFactory.CreateWinUiElement` 构造。
  - 当用户在桌面端点击按钮、切换开关、选择下拉项或拖动滑块触发 `ExecuteCommandAsync` 返回 `Success == false` 时，`ControlDashboardViewModel` 将 `ErrorMessage` 推送至面板顶部的状态反馈横幅（带错误级别高亮与关闭按钮），彻底告别“点击无反应”。

### 3. 桌面端 11 组件声明式 UI 渲染器保真度升级
- **语义化图标（`Icon`）映射器**：
  - 在桌面渲染器中内置语义化图标映射表（支持 Segoe Fluent Icons / Unicode 符号映射）：
    - `play` -> `▶` (`\uE768`)
    - `pause` -> `⏸` (`\uE769`)
    - `skip-prev` -> `⏮` (`\uE892`)
    - `skip-next` -> `⏭` (`\uE893`)
    - `shield-moon` / `display` -> `🌙` (`\uE708`)
    - `rocket` / `launch` -> `🚀` (`\uE768`)
    - `esports` / `gamepad` -> `🎮` (`\uE7FC`)
    - `volume` / `audio` -> `🔊` (`\uE767`)
    - `music` -> `🎵` (`\uEC4F`)
  - 当 `ButtonElementModel` 仅有 `Icon` 无 `Label` 时，按钮直接展示对应图标字符；同时有 `Icon` 与 `Label` 时组合展示 `"<Icon> <Label>"`；`Button` 的 `Icon` 支持 `$state.xxx` 动态绑定（如 `$state.playPauseIcon` 随播放状态在 `play` 与 `pause` 间实时切换）。
  - 当 `ImageElementModel` 的 `ResolvedSource` 为空（如当前无专辑封面）时，优雅降级渲染带圆角背景的占位图标框（根据 `Icon` 或默认音乐/图片符号），不再留白或崩溃。
- **表单与滑块控件完整标签布局**：
  - `Slider`：渲染为顶部水平行（左侧 `Label` 文本，右侧实时显示 `"{CurrentValue}{Unit}"` 如 `"65%"`）+ 下方 `Slider` 控件。
  - `Select`：当存在 `Label` 时，使用 `ComboBox.Header = model.Label` 展示字段标题。
  - `Input`：当存在 `Label` 时，使用 `TextBox.Header` / `PasswordBox.Header` 展示字段标题。
  - `Progress`：渲染为顶部水平行（左侧 `Label`，右侧 `"{ResolvedValue} / {Max}"`）+ 下方 `ProgressBar`。

### 4. 五大官方插件运行期体验与默认配置完善
- **`ezwin.media-playback`**：当系统无活跃媒体会话时，发布默认状态 `title: "当前无媒体播放"`、`artist: "打开音乐或视频应用后将在此同步"`、`status: "Stopped"`、`playPauseIcon: "play"`，并在 `ImageNode` 上设置默认 `Icon = "music"`。
- **`ezwin.application-launcher` 与 `ezwin.esports-mode`**：
  - `ApplicationLauncherPlugin` 在配置为空或首次初始化时提供内置安全默认白名单条目（如 Windows 记事本 `notepad`、计算器 `calc`、以及自动检测本机注册表的 `steam` `steam://open/main` 条目），使下拉框与启动按钮开箱即可体验；同时用户可通过配置文件覆盖或增删白名单。
  - `PluginManagementViewModel` 支持为选中插件读取其 `ConfigSchema` 或默认配置示例，在插件管理页提供“填入默认配置模板”与 JSON 语法格式校验提示。

### 5. 移动端 Expo 完整可运行入口与双端对齐
- 补齐 `mobile/index.js`（注册 Expo 根组件 `registerRootComponent(App)`）与 `mobile/babel.config.js`，确保 `npx expo start` 与 `npx tsc --noEmit` 开箱可跑。
- 校准移动端 `Select` 动态选项解析（同时兼容 `{id, name}` 与 `{value, label}` 结构）、按钮动态 `$state` 图标解析（如 `$state.playPauseIcon`）以及无封面时的 `Icon` 占位显示。

## 测试决策

- **好测试的判断标准**：只验证外部可观察行为（真实 HTTP/SSE 端点响应、插件真实状态输出、声明式 UI 模型与控件树的可观察属性及命令载荷），禁止在测试中通过手动注入假状态来跳过 SSE 订阅或静默吞掉异常。
- **将测试的核心入口**：
  1. **宿主进程与内置插件装配验证**：不手动覆盖 `Plugins:Directory`，验证宿主默认启动即可扫描加载全部 5 个内置官方插件，且 `/api/v3/identity` 返回有效端口与局域网地址列表。
  2. **桌面端全链路视图模型与 SSE 实时驱动验证**：通过真实 SSE 事件流推送 `state.changed` 与 `pairing.code_generated`，验证 `MainWindowViewModel` 自动驱动 `ControlDashboardViewModel` 卡片状态刷新、错误横幅提示及 `DevicePairingViewModel` 验证码更新。
  3. **桌面端与移动端 11 组件渲染保真验证**：验证动态 `$state` 按钮图标（`play`/`pause`）、滑块标签与单位格式化、下拉框 `{id, name}` 选项绑定及命令执行失败反馈。
- **可参考的同类测试**：`tests/EzWin.Host.Tests/`、`tests/EzWin.Desktop.Tests/`、`tests/EzWin.Plugins.Tests/` 与 `mobile/tests/`。

## 不在范围内

- 二期用户自定义可视化工作流编排器（Phase 2 Workflow Engine）。
- MSIX 应用商店签名打包与自动在线更新服务器。

## 补充说明

本规范直接针对第一轮快速开发中“单元测试通过但实机体验残缺”的痛点制定，所有子工单完成后均需由主控代理在本机真实拉起进程执行冒烟核验。
