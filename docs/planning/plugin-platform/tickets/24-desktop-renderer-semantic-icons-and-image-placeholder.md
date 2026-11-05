# 24 — 桌面端声明式 UI 渲染器——Button 与 Image 语义化图标映射及 $state 动态图标切换

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 桌面控制面板中的 Button 与 Image 完整渲染语义化图标与 $state 动态图标绑定（如媒体控制的上一首 ⏮、播放 ▶ / 暂停 ⏸、下一首 ⏭，护屏 🌙，电竞 🎮），彻底消灭仅配置 Icon 时显示为 "Action" 的问题；当 Image 的图片地址为空（如当前无专辑封面）时，优雅渲染带圆角背景与默认图标符号的占位框。

**前置依赖：** 21 — 移除桌面端静默吞异常代码并实现命令执行错误提示横幅

**状态：** ready-for-agent

- [ ] 新增语义化图标映射工具（将 `play`、`pause`、`skip-prev`、`skip-next`、`shield-moon`、`rocket`、`esports`、`music`、`audio` 等映射为直观的图标符号文本）。
- [ ] `ButtonElementModel` 新增 `RawIconBinding` 与 `ResolvedIcon` 属性，在 `RefreshFromState` 中支持解析 `$state.xxx` 动态图标（如 `$state.playPauseIcon`），并提供 `DisplayContent`（当有 `Icon` 与 `Label` 时组合显示，仅有 `Icon` 时显示映射后的图标符号，绝不回退为 `"Action"`）；`DesktopUiControlFactory.CreateWinUiButton` 监听 `DisplayContent` 变化实时更新按钮内容。
- [ ] `DesktopUiControlFactory.CreateWinUiImage` 在 `ResolvedSource` 为空或未加载图片时展示带浅色圆角背景的居中图标占位框，一旦 `ResolvedSource` 更新为有效 URL 则立即切换显示 `BitmapImage`。
