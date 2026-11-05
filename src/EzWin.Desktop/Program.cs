using EzWin.Desktop.Hosting;

namespace EzWin.Desktop;

/// <summary>
/// EzWinCommand 桌面管理端入口点。
/// 架构设计说明：
/// 基于纯 CLI .NET 8 SDK 的 WinUI 3 (Microsoft.WindowsAppSDK 非打包自包含模式) 桌面宿主，
/// 承载与移动端完全对称的 11 组件 DeclarativeUiEngine、四大管理 ViewModel 与单目录非打包按需启动。
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var supervisor = new HostProcessSupervisor();
        try
        {
            // 1. Ensure background host is running (silent auto-launch if needed)
            supervisor.EnsureHostRunningAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Warning] Could not connect to or start EzWin.Host: {ex.Message}");
        }

        // 2. Initialize WinUI 3 application and run message pump
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start((p) =>
        {
            var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(supervisor);
        });
    }
}
