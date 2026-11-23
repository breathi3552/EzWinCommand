using System.Diagnostics;
using System.Runtime.InteropServices;
using EzWin.Desktop.Hosting;

namespace EzWin.Desktop;

/// <summary>
/// EzWinCommand 桌面管理端入口点。
/// 架构设计说明：
/// 基于纯 CLI .NET 8 SDK 的 WinUI 3 (Microsoft.WindowsAppSDK 非打包自包含模式) 桌面宿主，
/// 承载与移动端完全对称的 11 组件 DeclarativeUiEngine、四大管理 ViewModel、动态端口解析、单实例激活与优雅关停联动。
/// </summary>
public static class Program
{
    public const string SingleInstanceMutexName = @"Local\EzWinCommand.Desktop.SingleInstance.Mutex";
    public const string BringToFrontEventName = @"Local\EzWinCommand.Desktop.BringToFront.Event";

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    [STAThread]
    public static void Main(string[] args)
    {
        // 1. 单实例互斥量保护：已有实例时唤醒前台并退出当前进程
        using var mutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var evt = EventWaitHandle.OpenExisting(BringToFrontEventName);
                evt.Set();
            }
            catch
            {
                TryBringExistingWindowToFront();
            }
            return;
        }

        using var bringToFrontEvent = new EventWaitHandle(false, EventResetMode.AutoReset, BringToFrontEventName);

        // 2. 初始化 WinAppSDK 运行时依赖
        try
        {
            XamlCheckProcessRequirements();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Warning] XamlCheckProcessRequirements failed: {ex.Message}");
        }

        var supervisor = new HostProcessSupervisor();

        // 3. 启动 WinUI 3 消息泵并呈现管理窗口
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start((p) =>
        {
            var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(supervisor, bringToFrontEvent);
        });
    }

    private static void TryBringExistingWindowToFront()
    {
        try
        {
            var current = Process.GetCurrentProcess();
            var existing = Process.GetProcessesByName(current.ProcessName)
                .FirstOrDefault(p => p.Id != current.Id);
            if (existing != null && existing.MainWindowHandle != IntPtr.Zero)
            {
                ShowWindow(existing.MainWindowHandle, SW_RESTORE);
                SetForegroundWindow(existing.MainWindowHandle);
            }
        }
        catch { }
    }
}
