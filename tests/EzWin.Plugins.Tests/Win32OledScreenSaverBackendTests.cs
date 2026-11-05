using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EzWin.Plugin.OledScreenSaver.Internal;
using Xunit;

namespace EzWin.Plugins.Tests;

public class Win32OledScreenSaverBackendTests
{
    [Fact]
    public void FallbackBackend_DoesNotThrow_AndReturnsDefaultValues()
    {
        using var fallback = new FallbackOledScreenSaverBackend();

        Assert.False(fallback.StartMonitoring(() => { }, () => { }));
        fallback.StopMonitoring();
        Assert.False(fallback.ShowCountdownWindow(5, () => { }));
        fallback.UpdateCountdownWindow(3);
        fallback.HideCountdownWindow();
        Assert.False(fallback.TurnOffDisplay());
        fallback.Dispose();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Win32Backend_Lifecycle_StartStopAndDispose_DoesNotThrow()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        using var backend = new Win32OledScreenSaverBackend();

        // 1. Show and update window
        bool shown = backend.ShowCountdownWindow(5, () => { });
        Assert.True(shown);

        backend.UpdateCountdownWindow(4);
        backend.HideCountdownWindow();

        // 2. Start monitoring
        bool monitored = backend.StartMonitoring(
            onKeyDown: () => { },
            onDisplayPowerOn: () => { });
        Assert.True(monitored);

        backend.StopMonitoring();

        // 3. Dispose is idempotent
        backend.Dispose();
        backend.Dispose();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Win32Backend_WindowTextContracts_MatchExpectedChineseCopy()
    {
        Assert.Equal("EzWin OLED 护屏倒计时", Win32OledScreenSaverBackend.WindowTitle);
        Assert.Equal("显示器即将关闭进入 OLED 护屏模式（按任意键盘按键可随时退出）", Win32OledScreenSaverBackend.NoticeMessageText);
        Assert.Equal("取消本次护屏", Win32OledScreenSaverBackend.CancelButtonText);
        Assert.Equal("5 秒后关闭显示器", Win32OledScreenSaverBackend.FormatRemainingText(5));
        Assert.Equal("0 秒后关闭显示器", Win32OledScreenSaverBackend.FormatRemainingText(0));
    }
}
