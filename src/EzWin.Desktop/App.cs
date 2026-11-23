using Microsoft.UI.Xaml;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.ViewModels;
using EzWin.Desktop.Views;

namespace EzWin.Desktop;

public class App : Application
{
    private readonly HostProcessSupervisor _supervisor;
    private readonly EventWaitHandle? _bringToFrontEvent;
    private MainWindow? _mainWindow;
    private bool _isDisposed;

    public App(HostProcessSupervisor supervisor, EventWaitHandle? bringToFrontEvent = null)
    {
        _supervisor = supervisor;
        _bringToFrontEvent = bringToFrontEvent;

        UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"[EzWin.Desktop UnhandledException] {e.Exception}");
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        try
        {
            Resources?.MergedDictionaries?.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        }
        catch
        {
            // Pure-code CLI build uses inbox WinUI 3 controls from Microsoft.ui.xaml.dll generic.xaml
        }

        var baseAddress = HostEndpointResolver.ResolveBaseAddress();
        var client = new EzWinHostClient(baseAddress: baseAddress);
        var mainVm = new MainWindowViewModel(client, _supervisor);
        _mainWindow = new MainWindow(mainVm);
        _mainWindow.Activate();
        _mainWindow.Closed += (_, _) => { _isDisposed = true; };

        if (_bringToFrontEvent != null)
        {
            var evt = _bringToFrontEvent;
            Task.Run(() =>
            {
                while (!_isDisposed)
                {
                    try
                    {
                        if (evt.WaitOne())
                        {
                            _mainWindow?.DispatcherQueue?.TryEnqueue(() =>
                            {
                                _mainWindow.BringToFront();
                            });
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
        }
    }
}
