# 06 — 媒体播放控制插件（ezwin.media-playback）

**要实现的行为：** 作为独立插件包加载后，监听 Windows 系统媒体会话（GSMTC），按优先级选定目标播放器，实时推送歌名、歌手、播放状态并将专辑封面注册为内容哈希资源；导出由 `Row`、`Column`、`Image`、`Text`、`Button` 通用组件拼装的媒体控制卡片，并响应上一首、播放/暂停、下一首命令。

**前置依赖：** 01 — 插件契约与宿主最小加载及命令执行闭环；02 — 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管

**状态：** ready-for-agent

- [ ] 独立插件项目 `EzWin.Plugin.MediaPlayback`（ID：`ezwin.media-playback`）仅引用 `EzWin.PluginAbstractions`。
- [ ] 封装 GSMTC 媒体会话适配层，实现多播放器稳定选取规则（播放中优先、其次暂停、同优先级保留原选择），事件驱动推送曲目、艺术家、播放状态。
- [ ] 提取专辑封面（限制最大体积）并通过 `RegisterResource` 注册内容哈希 ID，防止迟到封面覆盖新曲目。
- [ ] 纯粹使用通用组件（`Column`、`Row`、`Image`、`Text`、`Button`）构建媒体控制卡片 `UiDescriptor`，声明 `play_pause`、`previous`、`next` 命令。
- [ ] 通过插件契约入口测试验证多会话选取、封面资源哈希更新及播放控制命令结果。
