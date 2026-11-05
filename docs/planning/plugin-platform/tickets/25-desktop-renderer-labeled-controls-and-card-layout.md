# 25 — 桌面端声明式 UI 渲染器——Slider、Select、Input、Progress 与 Section 完整标签、实时数值/单位与卡片排版

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 桌面控制面板上的 Slider 完整展示左侧标题（Label）与右侧实时数值+单位（如“系统主音量  65%”），Select 与 Input 渲染字段标题（Header），Progress 展示标题与“当前值 / 最大值”，可折叠 Section（Expander）与插件卡片具备清晰的视觉层级与间距。

**前置依赖：** 21 — 移除桌面端静默吞异常代码并实现命令执行错误提示横幅

**状态：** ready-for-agent

- [ ] `SliderElementModel` 新增 `FormattedValueText` 属性（如 `"65%"`）；`DesktopUiControlFactory.CreateWinUiSlider` 将滑块包装为带顶部标签行（左侧 `Label`、右侧实时更新的 `FormattedValueText`）与底部 `Slider` 的组合容器。
- [ ] `DesktopUiControlFactory.CreateWinUiSelect` 为 `ComboBox` 设置 `Header = model.Label` 与 `HorizontalAlignment = HorizontalAlignment.Stretch`；`CreateWinUiInput` 为 `TextBox` / `PasswordBox` 设置 `Header = model.Label`。
- [ ] `DesktopUiControlFactory.CreateWinUiProgress` 将进度条包装为带顶部标签行（左侧 `Label`、右侧实时 `"{ResolvedValue:0} / {Max:0}"`）与底部 `ProgressBar` 的组合容器，并补齐单元测试。
