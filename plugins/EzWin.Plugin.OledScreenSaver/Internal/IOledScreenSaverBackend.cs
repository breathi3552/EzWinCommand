namespace EzWin.Plugin.OledScreenSaver.Internal;

/// <summary>
/// OLED 循环护屏系统后端接口（底层 Win32 消息循环、按键/电源监听、倒计时浮窗与关屏调用抽象）。
/// </summary>
public interface IOledScreenSaverBackend : IDisposable
{
    /// <summary>
    /// 启动按键 Raw Input 与显示器亮屏电源通知监听。
    /// </summary>
    bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn);

    /// <summary>
    /// 停止按键与显示器通知监听。
    /// </summary>
    void StopMonitoring();

    /// <summary>
    /// 显示本机倒计时浮窗。
    /// </summary>
    bool ShowCountdownWindow(int seconds, Action onCancel);

    /// <summary>
    /// 更新倒计时浮窗上的剩余秒数显示。
    /// </summary>
    void UpdateCountdownWindow(int remainingSeconds);

    /// <summary>
    /// 隐藏本机倒计时浮窗。
    /// </summary>
    void HideCountdownWindow();

    /// <summary>
    /// 请求全局关闭所有活动显示器 (SC_MONITORPOWER)。
    /// </summary>
    bool TurnOffDisplay();
}
