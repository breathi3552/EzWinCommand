using System.Windows;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.ViewModels;
using EzWin.Desktop.Views;

namespace EzWin.Desktop;

/// <summary>
/// EzWinCommand 桌面管理端入口点。
/// 架构设计说明：
/// 由于开发及构建环境采用纯 CLI .NET 8 SDK（无完整 Visual Studio XamlCompiler 环境），
/// EzWin.Desktop 采用纯代码声明式桌面宿主（承载与移动端完全对称的 11 组件 DeclarativeUiEngine、
/// 四大管理 ViewModel 与单目录非打包启动），确保代码与架构文档表述完全对齐，
/// 兼顾零 UI 内存常驻与跨环境一致编译。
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
            MessageBox.Show($"Could not connect to or start EzWin.Host: {ex.Message}", "EzWinCommand", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // 2. Initialize WPF application and client
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var client = new EzWinHostClient();
        var mainVm = new MainWindowViewModel(client, supervisor);
        var mainWindow = new MainWindow(mainVm);

        app.Run(mainWindow);
    }
}
