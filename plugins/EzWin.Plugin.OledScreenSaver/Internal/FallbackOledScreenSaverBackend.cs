namespace EzWin.Plugin.OledScreenSaver.Internal;

/// <summary>
/// 非 Windows 或无桌面/非交互环境的安全降级后端。
/// </summary>
public sealed class FallbackOledScreenSaverBackend : IOledScreenSaverBackend
{
    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn) => false;
    public void StopMonitoring() { }
    public bool ShowCountdownWindow(int seconds, Action onCancel) => false;
    public void UpdateCountdownWindow(int remainingSeconds) { }
    public void HideCountdownWindow() { }
    public bool TurnOffDisplay() => false;
    public void Dispose() { }
}
