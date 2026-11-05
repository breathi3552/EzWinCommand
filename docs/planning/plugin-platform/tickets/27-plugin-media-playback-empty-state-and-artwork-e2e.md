# 27 — ezwin.media-playback（媒体播放插件）无媒体空状态优雅展示、专辑封面资源加载与动态播放/暂停按钮联动

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 当系统未开启任何音乐或视频播放器时，“媒体播放”卡片优雅展示“当前无媒体播放”标题、“打开音乐或视频应用后将在此同步”副标题及默认音乐占位图标；当播放媒体时，实时显示曲目、艺术家、/api/v3/resources/{hash} 专辑封面图，播放/暂停按钮图标随状态在 ▶ 与 ⏸ 之间实时切换。

**前置依赖：** 19 — 五大官方插件随包内置部署, 24 — 桌面端声明式 UI 渲染器语义化图标映射

**状态：** ready-for-agent

- [ ] `MediaPlaybackPlugin` 在无活跃媒体会话或曲目标题为空时，发布友好空状态默认值：`title: "当前无媒体播放"`、`artist: "打开音乐或视频应用后将在此同步"`、`playPauseIcon: "play"`，并在声明式 UI 的 `ImageNode` 上声明 `Icon = "music"`。
- [ ] 确保 `ControlDashboardViewModel` 在调用 `DeclarativeUiEngine.BuildElement` 与 `OnStateUpdated` 时传入真实的宿主 `hostBaseUrl`（如 `http://127.0.0.1:8080`），使 `ImageElementModel` 将相对资源哈希解析为完整的 `http://127.0.0.1:8080/api/v3/resources/{hash}` 绝对 URL。
- [ ] 更新并补齐媒体插件空状态与桌面端封面 URL 拼接的自动化测试。
