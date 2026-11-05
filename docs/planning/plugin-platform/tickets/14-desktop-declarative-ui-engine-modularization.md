# 14 — [P2] 桌面端声明式 UI 渲染引擎（DeclarativeUiEngine）模块化拆分与多态重构

- **类型：** Implementation Ticket (Code Review Remediation — P2)
- **角色标签：** `status:done`, `area:desktop-renderer`
- **状态：** done
- **依赖：** 09, 13

## 1. 背景与问题定义

代码规范审查（Smell #2 & #3）指出：
- `src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs` 单文件长达 1152 行，同时包含 `StatePathResolver`、12 个声明式 UI 元素模型类、模型工厂 `switch` 以及 WPF 视图控件构建器 `switch`，存在明显的 **Divergent Change（发散式变化）** 与 **Repeated Switches（重复条件分支）** 异味。

## 2. 规范与设计方案

1. **按职责拆分为清晰的多文件模块**：
   - `src/EzWin.Desktop/Renderer/StatePathResolver.cs`：独立负责 `$state.xxx` JSON 路径求值、多占位符字符串插值与 `/api/v3/resources/{hash}` URL 解析。
   - `src/EzWin.Desktop/Renderer/Models/`：定义 `UiElementModel` 抽象基类及 11 个组件的强类型 Model（`UiElementModel.cs`、`LayoutElementModels.cs`、`DisplayElementModels.cs`、`InteractiveElementModels.cs`）；在 `UiElementModel` 上定义多态方法 `public abstract void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")`，将原本集中在 `DeclarativeUiEngine.RefreshElement` 中的巨型 `switch` 下沉到各个 Model 自身的多态实现中，容器类统一递归刷新子节点。
   - `src/EzWin.Desktop/Renderer/Views/DesktopUiControlFactory.cs`：独立负责将 `UiElementModel` 映射为桌面原生 UI 控件树（`CreateControl` / `CreateWpfElement`）。
   - `src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs`：保留精简的引擎门面（降至 141 行，远低于 200 行上限），对外保持原有公共 API 与类型命名空间 100% 兼容。

## 3. 验收标准（Acceptance Criteria）

- [x] `StatePathResolver`、`UiElementModel` 子类群、`DesktopUiControlFactory` 与 `DeclarativeUiEngine` 物理拆分为独立文件，`DeclarativeUiEngine.cs` 行数降至 250 行以内（实际 141 行）。
- [x] 状态刷新逻辑通过 `UiElementModel` 的多态方法分发，消除 `RefreshElement` 中的重复类型 `switch`。
- [x] `EzWin.Desktop.Tests` 全部现有及新增测试 100% 通过。

## 4. 交付物与验证证据

1. **物理模块与多态实现**：
   - `src/EzWin.Desktop/Renderer/StatePathResolver.cs`：独立承载 `$state.xxx` 路径求值、模板插值与 `/api/v3/resources/{hash}` 路径解析。
   - `src/EzWin.Desktop/Renderer/Models/UiElementModel.cs`：定义 `UiElementModel`、`UiContainerElementModel` 基类与通用多态刷新契约 `RefreshFromState`。
   - `src/EzWin.Desktop/Renderer/Models/LayoutElementModels.cs`：包含 `SectionElementModel`、`RowElementModel`、`ColumnElementModel` 容器模型。
   - `src/EzWin.Desktop/Renderer/Models/DisplayElementModels.cs`：包含 `TextElementModel`、`ImageElementModel`（支持 `BaseUrl` 与资源 URL 多态刷新）、`ProgressElementModel` 展示模型。
   - `src/EzWin.Desktop/Renderer/Models/InteractiveElementModels.cs`：包含 `ButtonElementModel`、`InputElementModel`、`SwitchElementModel`、`SelectElementModel`、`SliderElementModel` 交互模型。
   - `src/EzWin.Desktop/Renderer/Views/DesktopUiControlFactory.cs`：独立承载 WPF 视图控件映射构建工厂。
   - `src/EzWin.Desktop/Renderer/DeclarativeUiEngine.cs`：精简为 141 行门面，彻底移除 `RefreshElement` 中的重复类型分支，委托 `model.RefreshFromState`。
2. **测试验证**：
   - `tests/EzWin.Desktop.Tests/DeclarativeUiEngineTests.cs`：新增 `StatePathResolver_ResolveResourceUrl`、`ImageElementModel_RefreshFromState_ResolvesResourceUrlWithHostBaseUrl`、`UiElementModel_RefreshFromState_PolymorphicDispatchRecursivelyUpdatesHierarchy`、`DeclarativeUiEngine_RefreshElement_DispatchesPolymorphically`、`DesktopUiControlFactory_CreateControl_CreatesCorrespondingWpfElements` 等 5 项新测试。
   - `dotnet test` 结果：Host、Plugins、Desktop 共 211 项测试全部通过（失败 0）。
