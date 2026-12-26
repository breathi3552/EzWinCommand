using EzWin.Plugin.OledScreenSaver.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.OledScreenSaver;

public class OledScreenSaverPlugin : IPlugin
{
    public const int InitialCountdownSeconds = 5;
    public const int WakeCountdownSeconds = 60;

    private readonly IOledScreenSaverBackend? _injectedBackend;
    private readonly Func<IOledTicker> _tickerFactory;
    private readonly object _lock = new();

    private IPluginHostContext? _hostContext;
    private string _phase = OledPhase.Idle;
    private int _remainingSeconds;
    private int _totalSeconds = WakeCountdownSeconds;
    private string _statusText = "未在护屏";
    private long _generation;
    private IOledScreenSaverBackend? _backend;
    private IOledTicker? _currentTicker;
    private long _countdown;

    public OledScreenSaverPlugin()
    {
        _tickerFactory = static () => new SystemTimerTicker();
    }

    public OledScreenSaverPlugin(IOledScreenSaverBackend backend) : this(backend, () => new SystemTimerTicker())
    {
    }

    public OledScreenSaverPlugin(IOledScreenSaverBackend backend, Func<IOledTicker> tickerFactory)
    {
        _injectedBackend = backend ?? throw new ArgumentNullException(nameof(backend));
        _tickerFactory = tickerFactory ?? throw new ArgumentNullException(nameof(tickerFactory));
    }

    private static IOledScreenSaverBackend CreateDefaultBackend() =>
        OperatingSystem.IsWindows() ? new Win32OledScreenSaverBackend() : new FallbackOledScreenSaverBackend();

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "start_protection",
                    Title = "进入护屏",
                    Description = "进入 OLED 循环护屏：5 秒后关闭显示器，每次亮屏后再等待 60 秒关屏"
                }
            },
            Ui = new UiDescriptor
            {
                Root = new ColumnNode
                {
                    Children = new List<UiNode>
                    {
                        new RowNode
                        {
                            Justify = "space-between",
                            Align = "center",
                            Children = new List<UiNode>
                            {
                                new TextNode
                                {
                                    Value = "OLED 护屏",
                                    Variant = "title"
                                },
                                new TextNode
                                {
                                    Value = "$state.statusText",
                                    Variant = "badge"
                                }
                            }
                        },
                        new ProgressNode
                        {
                            Value = "$state.progressPercent",
                            Max = 100.0,
                            Label = "护屏倒计时进度（%）"
                        },
                        new RowNode
                        {
                            Children = new List<UiNode>
                            {
                                new ButtonNode
                                {
                                    Label = "进入护屏",
                                    Icon = "shield-moon",
                                    Command = "start_protection",
                                    Variant = "primary"
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    public Task InitializeAsync(IPluginHostContext context, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _hostContext = context;
            PublishCurrentState();
        }
        return Task.CompletedTask;
    }

    public Task OnConfigChangedAsync(string configJson, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public Task<CommandResult> ExecuteAsync(
        string commandId,
        string? argsJson,
        CancellationToken cancellationToken = default)
    {
        if (commandId != "start_protection")
            return Task.FromResult(CommandResult.Fail($"未知命令：'{commandId}'", "COMMAND_NOT_FOUND"));
        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(StartProtection());
        }
    }

    private CommandResult StartProtection()
    {
        if (_hostContext is null)
            return CommandResult.Fail("OLED 护屏插件当前不可用。", "OLED_UNAVAILABLE");

        EndProtection();
        var generation = _generation;
        try
        {
            var backend = _injectedBackend ?? CreateDefaultBackend();
            _backend = backend;
            if (!backend.StartMonitoring(() => Cancel(generation), () => DisplayPoweredOn(generation)))
                throw new InvalidOperationException("无法初始化键盘与显示器电源监听。");
            StartCountdown(generation, InitialCountdownSeconds, OledPhase.InitialCountdown);
            return CommandResult.Ok("已进入护屏，5 秒后关闭显示器");
        }
        catch (Exception ex)
        {
            FailProtection("进入 OLED 护屏失败。", ex);
            return CommandResult.Fail($"进入护屏失败：{ex.Message}", "OLED_START_FAILED");
        }
    }

    private void StartCountdown(long generation, int seconds, string phase)
    {
        var countdown = ++_countdown;
        if (!_backend!.ShowCountdownWindow(seconds, () => Cancel(generation, countdown)))
            throw new InvalidOperationException("无法显示本机倒计时窗口。");

        _phase = phase;
        _remainingSeconds = _totalSeconds = seconds;
        UpdateCountdownText();
        _currentTicker = _tickerFactory();
        _currentTicker.Start(TimeSpan.FromSeconds(1), () => Tick(generation, countdown));
        PublishCurrentState();
    }

    private void Tick(long generation, long countdown)
    {
        lock (_lock)
        {
            if (_generation != generation || _countdown != countdown || _currentTicker is null) return;

            try
            {
                if (--_remainingSeconds > 0)
                {
                    _backend!.UpdateCountdownWindow(_remainingSeconds);
                    UpdateCountdownText();
                    PublishCurrentState();
                    return;
                }

                StopTicker();
                _backend!.HideCountdownWindow();
                if (!_backend.TurnOffDisplay())
                    throw new InvalidOperationException("SC_MONITORPOWER 关屏请求未送达。");

                _phase = OledPhase.ScreenOff;
                _totalSeconds = WakeCountdownSeconds;
                _statusText = "已请求关闭显示器，等待唤醒…";
                PublishCurrentState();
            }
            catch (Exception ex)
            {
                FailProtection("执行 OLED 倒计时或关屏失败。", ex);
            }
        }
    }

    private void DisplayPoweredOn(long generation)
    {
        lock (_lock)
        {
            if (_generation != generation || _phase != OledPhase.ScreenOff) return;
            try
            {
                StartCountdown(generation, WakeCountdownSeconds, OledPhase.WakeCountdown);
            }
            catch (Exception ex)
            {
                FailProtection("启动 OLED 唤醒再保护失败。", ex);
            }
        }
    }

    private void Cancel(long generation, long? countdown = null)
    {
        lock (_lock)
        {
            if (_generation != generation || (countdown.HasValue && _countdown != countdown.Value)) return;
            EndProtection();
            PublishCurrentState();
        }
    }

    private void FailProtection(string message, Exception exception)
    {
        EndProtection();
        _statusText = message;
        _hostContext?.ReportFault(message, exception);
        PublishCurrentState();
    }

    private void EndProtection()
    {
        _generation++;
        StopTicker();
        if (_backend is { } backend)
        {
            _backend = null;
            backend.Dispose();
        }
        _phase = OledPhase.Idle;
        _remainingSeconds = 0;
        _totalSeconds = WakeCountdownSeconds;
        _statusText = "未在护屏";
    }

    private void StopTicker()
    {
        _currentTicker?.Dispose();
        _currentTicker = null;
    }

    private void UpdateCountdownText() =>
        _statusText = _phase == OledPhase.InitialCountdown
            ? $"将在 {_remainingSeconds} 秒后关闭显示器"
            : $"唤醒后将在 {_remainingSeconds} 秒后再次关闭显示器";

    private void PublishCurrentState()
    {
        var percent = _totalSeconds > 0 ? Math.Round(_remainingSeconds * 100.0 / _totalSeconds, 1) : 0;
        var state = new OledScreenSaverPluginState
        {
            Phase = _phase,
            IsActive = _phase != OledPhase.Idle,
            RemainingSeconds = _remainingSeconds,
            TotalSeconds = _totalSeconds,
            ProgressPercent = percent,
            StatusText = _statusText
        };
        _hostContext?.PublishState(state);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            EndProtection();
            PublishCurrentState();
            _hostContext = null;
        }

        return Task.CompletedTask;
    }
}
