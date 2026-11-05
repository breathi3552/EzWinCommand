namespace EzWin.Desktop.Renderer;

/// <summary>
/// 声明式 UI 控件描述符，提供元素模型到 WinUI 3 原生控件类型的强类型映射。
/// 既可在单元测试中 100% 验证类型映射体系，也可作为 WinUI 3 动态构建的元数据。
/// </summary>
public sealed record DesktopUiControlDescriptor(
    Type TargetControlType,
    string ControlTypeName,
    string Category,
    UiElementModel SourceModel
);
