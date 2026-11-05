using Microsoft.UI.Xaml;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.ViewModels;
using EzWin.Desktop.Views;

namespace EzWin.Desktop;

public class App : Application
{
    private readonly HostProcessSupervisor _supervisor;
    private MainWindow? _mainWindow;

    public App(HostProcessSupervisor supervisor)
    {
        _supervisor = supervisor;

        UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"[EzWin.Desktop UnhandledException] {e.Exception}");
            e.Handled = true;
        };

        try
        {
            Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[EzWin.Desktop] Failed to load XamlControlsResources: {ex.Message}");
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        var client = new EzWinHostClient();
        var mainVm = new MainWindowViewModel(client, _supervisor);
        _mainWindow = new MainWindow(mainVm);
        _mainWindow.Activate();
    }
}
