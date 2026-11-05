# 14 — [P2] 桌面端声明式 UI 渲染引擎（DeclarativeUiEngine）模块化拆分与多态重构

- **类型：** Implementation Ticket (Code Review Remediation — P2)
- **角色标签：** `status:ready`, `area:desktop-renderer`
- **状态：** ready-for-agent
- **依赖：** 09, 13

## 1. 背景与问题定义

代码规范审查（Smell #2 & #3）指出：
- `src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs` 单文件长达 1152 行，同时包含 `StatePathResolver`、12 个声明式 UI 元素模型类、模型工厂 `switch` 以及 WPF 视图控件构建器 `switch`，存在明显的 **Divergent Change（发散式变化）** 与 **Repeated Switches（重复条件分支）** 异味。

## 2. 规范与设计方案

1. **按职责拆分为清晰的多文件模块**：
   - `src/EzWin.Desktop/Renderer/StatePathResolver.cs`：独立负责 `$state.xxx` JSON 路径求值、多占位符字符串插值与 `/api/v3/resources/{hash}` URL 解析。
   - `src/EzWin.Desktop/Renderer/Models/UiElementModels.cs`（或按容器/展示/交互分文件）：定义 `UiElementModel` 抽象基类及 11 个组件的强类型 Model；在 `UiElementModel` 上定义多态方法 `public abstract void RefreshFromState(JsonElement stateRoot, string hostBaseUrl)`，将原本集中在 `DeclarativeUiEngine.RefreshElement` 中的巨型 `switch` 下沉到各个 Model 自身的多态实现中！
   - `src/EzWin.Desktop/Renderer/Views/DesktopUiControlFactory.cs`：独立负责将 `UiElementModel` 映射为桌面原生 UI 控件树。
   - `src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs`：保留精简的引擎门面（不超过 250 行），对外保持原有公共 API 与类型命名空间 100% 兼容。

## 3. 验收标准（Acceptance Criteria）

- [ ] `StatePathResolver`、`UiElementModel` 子类群、`DesktopUiControlFactory` 与 `DeclarativeUiEngine` 物理拆分为独立文件，`DeclarativeUiEngine.cs` 行数降至 250 行以内。
- [ ] 状态刷新逻辑通过 `UiElementModel` 的多态方法分发，消除 `RefreshElement` 中的重复类型 `switch`。
- [ ] `EzWin.Desktop.Tests` 全部现有及新增测试 100% 通过。
