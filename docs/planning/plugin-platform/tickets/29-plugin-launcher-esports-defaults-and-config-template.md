# 29 — ezwin.application-launcher 与 ezwin.esports-mode 开箱预置安全白名单及“插件管理”页默认配置模板生成

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户首次打开应用无需手写 JSON 配置文件，应用启动器即预置开箱可用的本机安全白名单应用（Windows 记事本 notepad、计算器 calc、Steam 客户端 steam://open/main），下拉框直接显示候选应用列表，电竞模式也可直接调用；同时在桌面端“插件管理”页选中任一插件时，可一键“填入默认配置模板”并在保存前校验 JSON 语法。

**前置依赖：** 19 — 五大官方插件随包内置部署, 21 — 桌面端命令执行错误提示横幅, 25 — 桌面端声明式 UI 渲染器完整标签与卡片排版

**状态：** ready-for-agent

- [ ] `ApplicationLauncherPlugin` 在宿主未提供自定义配置（或 `entries` 为空）时，自动加载内置安全默认白名单（`notepad` -> `notepad.exe`、`calc` -> `calc.exe`、`steam` -> `steam://open/main` 进程名 `steam`），并在 `Describe().Ui` 中增加基于 `$state.entries` 的 `SelectNode` + “启动选中应用”按钮（保留折叠高级面板），实现零配置开箱可用。
- [ ] `PluginManagementViewModel` 与 `PluginManagementView` 新增“填入默认配置模板”（根据插件 `Id` 或 `ConfigSchema` 生成格式化示例 JSON）以及保存前客户端 JSON 语法预校验，错误原因直接显示在状态栏。
- [ ] 补齐默认白名单开箱启动、电竞模式联动与插件配置模板生成的自动化测试。
