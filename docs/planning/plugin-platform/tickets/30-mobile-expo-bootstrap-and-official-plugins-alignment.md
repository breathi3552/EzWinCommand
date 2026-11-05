# 30 — 移动端 Expo 启动入口（index.js、babel.config.js）补齐与五大官方插件 11 组件渲染端到端对齐

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 移动端目录具备完整的 Expo CLI 启动入口文件（index.js、babel.config.js），用户连接电脑端 8080 端口完成 4 位验证码配对后，手机控制面板完整渲染并实时操控全部 5 张官方插件卡片（兼容声卡 {id, name} 下拉选项、按钮 $state.playPauseIcon 动态图标切换、专辑封面 URL 拼接与无封面占位图、命令失败错误提示）。

**前置依赖：** 18 — EzWin.Host 真实 Kestrel 端口绑定, 26 — 音频插件校准, 27 — 媒体插件校准, 28 — OLED 插件校准, 29 — 启动器与电竞模式校准

**状态：** ready-for-agent

- [ ] 在 `mobile/` 下补齐 `index.js`（调用 `registerRootComponent(App)`）与 `babel.config.js`（`babel-preset-expo`），确保 Expo CLI 标准入口完整。
- [ ] 检查并增强 `mobile/src/renderer/`：`Select` 动态 `optionsBinding` 同时兼容 `{ id, name }`（音频插件与启动器插件输出格式）与 `{ value, label }`；`Button` 的 `icon` 属性支持解析 `$state.xxx` 动态状态路径（如 `$state.playPauseIcon`）；`Image` 在 `source` 为空时优雅渲染 `icon` 占位符。
- [ ] 在 `mobile/tests/renderer/officialPluginsRendering.test.ts` 中使用五大官方插件最新真实 `Describe().Ui` 与状态快照跑通端到端渲染与命令交互测试，确保 `npm test -- --run` 与 `npx tsc --noEmit` 100% 通过。
