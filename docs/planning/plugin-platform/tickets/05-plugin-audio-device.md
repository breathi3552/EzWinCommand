# 05 — 音量与音频设备插件（ezwin.audio-device）

**要实现的行为：** 作为独立插件包加载后，实时向服务端推送系统主音量（0–100）及活动输入/输出音频设备列表，导出由通用 `Slider` 与两个 `Select` 组成的界面描述，并响应调节主音量与切换默认输出/输入音频设备（支持指定角色）的命令。

**前置依赖：** 01 — 插件契约与宿主最小加载及命令执行闭环；02 — 全局实时状态快照、单条多路复用 SSE 事件流与二进制资源托管

**状态：** ready-for-agent

- [ ] 独立插件项目 `EzWin.Plugin.AudioDevice`（ID：`ezwin.audio-device`）仅引用 `EzWin.PluginAbstractions`，编译后自动投递至开发插件目录。
- [ ] 封装 Windows Core Audio / PolicyConfig 适配接口，实时推送主音量（0–100）、输出设备列表、输入设备列表及当前默认设备 ID；设备增删或默认设备变化时自动重绑音量通知。
- [ ] 声明 `set_volume`、`set_default_output`（支持指定默认角色覆盖范围）、`set_default_input` 命令与参数 Schema。
- [ ] 使用通用 `Slider`（绑定主音量）与两个 `Select`（绑定输出/输入设备列表）构建 `UiDescriptor`。
- [ ] 通过插件契约入口测试验证状态推送、音量设置、默认设备角色切换与无效设备拒绝。
