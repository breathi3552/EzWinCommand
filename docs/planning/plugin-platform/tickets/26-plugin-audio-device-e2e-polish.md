# 26 — ezwin.audio-device（音频设备插件）实机声卡枚举、静音开关、主音量滑块与输出/输入切换端到端校准

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户在桌面控制面板的“音频设备”卡片中可直接查看并操控当前系统主音量滑块（0-100%）、静音状态开关（Switch）以及默认输出/输入声卡下拉框，所有操作在真实 Windows Core Audio 下即时生效并通过 SSE 同步回界面。

**前置依赖：** 19 — 五大官方插件随包内置部署, 25 — 桌面端声明式 UI 渲染器完整标签与卡片排版

**状态：** ready-for-agent

- [ ] `AudioDevicePlugin` 新增 `set_mute` 命令（设置主输出静音状态 `{ "isMuted": true/false }`）并在声明式 UI 树中补充静音 `SwitchNode`（绑定 `$state.isMuted` -> `set_mute`），配合 `IAudioDeviceBackend.SetMute(bool isMuted)` 与 `WindowsCoreAudioBackend` 的 `SetMute` 实现。
- [ ] 校准 `AudioDevicePlugin` 在无音频设备或虚拟环境下的友好占位选项，确保桌面端 `SelectElementModel` 初始加载即正确选中当前默认输出/输入设备 ID 而不误触发冗余切换命令。
- [ ] 补齐 `set_mute` 与音频卡片声明式 UI 树的单元测试。
