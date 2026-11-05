# 17 — 第二轮代码审查（v2）全量问题收敛：桌面 Input 交互补完、OLED 严格键盘退出、托盘路径与规范索引对齐

- **类型：** Implementation Ticket (Code Review v2 Remediation)
- **状态：** done
- **依赖：** 07, 09, 14, 15, 16

## 1. 待修复项清单

1. **桌面端 `InputElementModel` 与 `DesktopUiControlFactory` 补完及多态消重（Spec #1 & Standards 异味）**：
   - `src/EzWin.Desktop/Renderer/Models/InteractiveElementModels.cs`：`InputElementModel.RefreshFromState` 支持解析 `DefaultValue` 中的 `$state.xxx` 路径与模板插值（当用户未处于本地脏编辑态时同步更新 `Value`）。
   - `src/EzWin.Desktop/Renderer/Views/DesktopUiControlFactory.cs`：为 WinUI 3 `TextBox` 与 `PasswordBox` 设置 `PlaceholderText = model.Placeholder ?? string.Empty`，并在配置了单框直发 `Command` 时监听回车键（`KeyDown` 中 `e.Key == Windows.System.VirtualKey.Enter`）触发 `model.SubmitAsync()`。
   - 在 `UiElementModel` 基类上新增多态方法 `public abstract DesktopUiControlDescriptor DescribeControl();`，由各子类自身返回描述符，消除 `DesktopUiControlFactory.Describe` 中的平行 `switch`。
2. **`SystemTrayHost` 开发期拉起 `EzWin.Desktop` 路径对齐（Spec #3）**：
   - `src/EzWin.Host/Hosting/SystemTrayHost.cs`：更新开发期桌面端可执行文件探测路径，优先匹配 WinUI 3 目标框架输出目录 `src/EzWin.Desktop/bin/Debug/net8.0-windows10.0.19041.0/win-x64/EzWin.Desktop.exe`（兼顾同目录部署路径）。
3. **`ezwin.oled-screen-saver` 严格遵循仅本机键盘退出规范（Spec #2 / `OLED-01`, `OLED-07`）**：
   - `plugins/EzWin.Plugin.OledScreenSaver/OledScreenSaverPlugin.cs`：移除未在原始需求中定义的远端 `cancel_protection` 命令与按钮，确保进入护屏后仅响应本机物理键盘按键（`WM_INPUT` Raw Input）退出，完全符合 `OLED-01` 与 `OLED-07`。同步更新相关插件测试与移动端渲染测试。
4. **工单标签规范与 `GLOSSARY-MAP.md` 索引对齐（Standards #1 & 提示 #1）**：
   - 清理 `docs/planning/plugin-platform/tickets/12-*.md` ~ `16-*.md` 中的非标角色标签行，严格遵守 `docs/agents/triage-labels.md`。
   - 在 `GLOSSARY-MAP.md` 中登记 `docs/adr/0001` ~ `0006` 架构决策索引，符合 `docs/agents/domain.md`。

## 2. 验收标准（Acceptance Criteria）

- [x] `InputElementModel` 支持 `$state` 默认值解析，WinUI 3 `TextBox`/`PasswordBox` 设置 `PlaceholderText` 与回车触发 `SubmitAsync`，并通过 `UiElementModel.DescribeControl()` 多态方法消除 `DesktopUiControlFactory` 重复 `switch`。
- [x] `SystemTrayHost` 准确解析 `net8.0-windows10.0.19041.0/win-x64/EzWin.Desktop.exe` 路径。
- [x] `OledScreenSaverPlugin` 仅暴露 `start_protection` 命令并仅由本机键盘按键退出。
- [x] `tickets/12-*.md` ~ `17-*.md` 符合 `triage-labels.md`，`GLOSSARY-MAP.md` 完整收录 `ADR 0001–0006`。
- [x] 全仓 `.NET` 测试与 `mobile/` 测试 100% 通过。
