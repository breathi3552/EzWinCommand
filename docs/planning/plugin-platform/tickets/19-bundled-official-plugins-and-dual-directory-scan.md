# 19 — 五大官方插件随包内置部署（bundled-plugins）与宿主双目录合并加载（剔除测试假插件）

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户构建或发布 EzWin.Host 后无需手动拷贝插件目录，直接启动 EzWin.Host 即可通过内置插件目录自动发现并加载全部 5 个官方插件（ezwin.audio-device、ezwin.media-playback、ezwin.oled-screen-saver、ezwin.application-launcher、ezwin.esports-mode），且绝不混入测试专用假插件（test.plugin-*）；当用户在数据目录安装了同名插件更新包时，优先加载用户数据目录中的版本。

**前置依赖：** 18 — EzWin.Host 真实 Kestrel 端口绑定（0.0.0.0:8080）与 /api/v3/identity 局域网 IP/端口真实暴露

**状态：** ready-for-agent

- [ ] 更新构建目标（`Directory.Build.targets` 或 `src/EzWin.Host/EzWin.Host.csproj`），将 `plugins/` 下的 5 个官方插件构建产物自动同步至 `EzWin.Host` 输出目录下的 `bundled-plugins/<plugin-id>/` 目录（严禁复制 `tests/TestPlugins/` 下的 `test.plugin-a` 与 `test.plugin-b`）。
- [ ] `HostStoragePaths` 与 `PluginManager` 支持双目录合并扫描：当未显式指定单一定制测试目录时，同时扫描用户插件目录（`%LocalAppData%\EzWinCommand\plugins`）与宿主程序内置目录（`<AppContext.BaseDirectory>\bundled-plugins`）；若同一 `pluginId` 在两个目录均存在，优先采用用户插件目录版本。
- [ ] 不设置任何环境变量直接启动 `EzWin.Host.exe` 时，`GET http://127.0.0.1:8080/api/v3/catalog` 立即返回完整的 5 个官方插件列表。
