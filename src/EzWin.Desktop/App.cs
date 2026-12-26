using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.ViewModels;
using EzWin.Desktop.Views;

namespace EzWin.Desktop;

public class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _xamlMetaDataProvider = new();
    private readonly HostProcessSupervisor _supervisor;
    private readonly EventWaitHandle? _bringToFrontEvent;
    private MainWindow? _mainWindow;

    public IXamlType GetXamlType(Type type) => _xamlMetaDataProvider.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _xamlMetaDataProvider.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _xamlMetaDataProvider.GetXmlnsDefinitions();

    public App(HostProcessSupervisor supervisor, EventWaitHandle? bringToFrontEvent = null)
    {
        _supervisor = supervisor;
        _bringToFrontEvent = bringToFrontEvent;

        UnhandledException += (_, e) =>
        {
            try
            {
                var logDir = Path.Combine(HostEndpointResolver.ResolveDataDirectory(), "logs");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(
                    Path.Combine(logDir, "desktop.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [ERR] [UnhandledException] {e.Exception}{Environment.NewLine}");
            }
            catch { }
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());

        var baseAddress = HostEndpointResolver.ResolveBaseAddress();
        var client = new EzWinHostClient(baseAddress: baseAddress);
        var mainVm = new MainWindowViewModel(client, _supervisor);
        _mainWindow = new MainWindow(mainVm);
        _mainWindow.Activate();
        // 托盘退出只影响本次登录会话；即使 SSE 暂时离线，窗口也能正常收到关闭请求。
        var queue = _mainWindow.DispatcherQueue;
        var exit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\EzWinCommand.Desktop.Exit");
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exit,
            (_, _) => queue.TryEnqueue(() => _mainWindow?.Close()), null, Timeout.Infinite, true);
        var activateWait = _bringToFrontEvent == null ? null : ThreadPool.RegisterWaitForSingleObject(
            _bringToFrontEvent, (_, _) => queue.TryEnqueue(() => _mainWindow?.BringToFront()),
            null, Timeout.Infinite, false);
        _mainWindow.Closed += (_, _) =>
        {
            activateWait?.Unregister(null);
            exitWait.Unregister(null);
            exit.Dispose();
            _mainWindow = null;
        };
    }
}
