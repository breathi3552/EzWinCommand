using System.Windows;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.ViewModels;
using EzWin.Desktop.Views;

namespace EzWin.Desktop;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            // 1. Ensure background host is running (silent auto-launch if needed)
            var supervisor = new HostProcessSupervisor();
            supervisor.EnsureHostRunningAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not connect to or start EzWin.Host: {ex.Message}", "EzWinCommand", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // 2. Initialize WPF application and client
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var client = new EzWinHostClient();
        var mainVm = new MainWindowViewModel(client);
        var mainWindow = new MainWindow(mainVm);

        app.Run(mainWindow);
    }
}
