# 21 — 移除桌面端静默吞异常代码（catch { VisualElement = null }）并实现命令执行错误提示横幅

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 桌面端视图模型仅维护跨线程安全的 UiElementModel 树，由 ControlDashboardView 在 WinUI 3 UI 线程上直接构造真实控件树（彻底移除吞掉异常的空 catch）；当用户点击按钮、切换开关、选择下拉项或拖动滑块触发插件命令返回失败或网络异常时，控制面板顶部立即弹出醒目的错误提示横幅（展示插件名称、错误码与原因，支持关闭）。

**前置依赖：** 20 — WinUI 3 桌面端进程启动加固与非阻塞秒开主窗口

**状态：** ready-for-agent

- [ ] 移除 `ControlDashboardViewModel` 中创建 `VisualElement` 的 `try/catch { card.VisualElement = null; }`，改为由 `ControlDashboardView` 在 UI 线程根据 `card.UiModel` 调用 `DesktopUiControlFactory.CreateWinUiElement`。
- [ ] `ControlDashboardViewModel` 新增 `LastErrorMessage`、`HasError` 属性与 `DismissError()` 方法；包装传递给 `DeclarativeUiEngine.BuildElement` 的命令执行委托，当 `CommandResult.Success == false` 或抛出异常时自动设置 `LastErrorMessage`。
- [ ] `ControlDashboardView` 顶部新增错误提示横幅（高亮红色边框/背景、错误详情文本与“关闭”按钮），随 `HasError` 与 `LastErrorMessage` 动态显示/隐藏，并包含完整单元测试。
