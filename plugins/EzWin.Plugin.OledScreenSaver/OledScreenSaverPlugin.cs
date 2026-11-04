using System.Runtime.InteropServices;
using EzWin.Plugin.OledScreenSaver.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using Microsoft.Extensions.Logging;

namespace EzWin.Plugin.OledScreenSaver;

public class OledScreenSaverPlugin : IPlugin
{
    public const int InitialCountdownSeconds = 5;
    public const int WakeCountdownSeconds = 60;

    private readonly IOledScreenSaverBackend _backend;
    private readonly Func<IOledTicker> _tickerFactory;
    private readonly object _lock = new();

    private IPluginHostContext? _hostContext;
    private string _phase = OledPhase.Idle;
    private int _remainingSeconds;
    private int _totalSeconds;
    private string _statusText = "未启用";
    private long _generation;
    private IOledTicker? _currentTicker;
    private bool _isStopped;

    public OledScreenSaverPlugin() : this(CreateDefaultBackend(), () => new SystemTimerTicker())
    {
    }

    public OledScreenSaverPlugin(IOledScreenSaverBackend backend) : this(backend, () => new SystemTimerTicker())
    {
    }

    public OledScreenSaverPlugin(IOledScreenSaverBackend backend, Func<IOledTicker> tickerFactory)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _tickerFactory = tickerFactory ?? throw new ArgumentNullException(nameof(tickerFactory));
    }

    private static IOledScreenSaverBackend CreateDefaultBackend()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                return new Win32OledScreenSaverBackend();
            }
            catch
            {
                return new FallbackOledScreenSaverBackend();
            }
        }
        return new FallbackOledScreenSaverBackend();
    }

    public PluginDescriptor Describe()
    {
        return new PluginDescriptor
        {
            Commands = new List<CommandDescriptor>
            {
                new()
                {
                    Id = "start_protection",
                    Title = "启动护屏",
                    Description = "启动 OLED 循环护屏流程（5 秒后关闭显示器，亮屏后循环 60 秒再保护）"
                },
                new()
                {
                    Id = "cancel_protection",
                    Title = "取消护屏",
                    Description = "取消当前的 OLED 护屏流程并恢复空闲"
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
                            Value = "$state.remainingSeconds",
                            Max = 60.0,
                            Label = "倒计时（秒）"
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
        _hostContext = context;
        PublishCurrentState();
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
        return commandId switch
        {
            "start_protection" => Task.FromResult(HandleStartProtection()),
            "cancel_protection" => Task.FromResult(HandleCancelProtection()),
            _ => Task.FromResult(CommandResult.Fail($"未知命令：'{commandId}'"))
        };
    }

    private CommandResult HandleStartProtection()
    {
        long currentGen;
        lock (_lock)
        {
            if (_isStopped)
            {
                return CommandResult.Fail("插件已停止");
            }

            _generation++;
            currentGen = _generation;

            _currentTicker?.Stop();
            _currentTicker?.Dispose();
            _currentTicker = null;
        }

        _backend.HideCountdownWindow();

        bool monitoringStarted = false;
        try
        {
            monitoringStarted = _backend.StartMonitoring(
                onKeyDown: () => HandleKeyDown(currentGen),
                onDisplayPowerOn: () => HandleDisplayPowerOn(currentGen));
        }
        catch (Exception ex)
        {
            _hostContext?.Logger?.LogError(ex, "启动 OLED 护屏监听异常");
        }

        if (!monitoringStarted)
        {
            _hostContext?.ReportFault("启动 OLED 护屏监听失败");
            lock (_lock)
            {
                if (_generation == currentGen)
                {
                    DeactivateLocked();
                    PublishCurrentState();
                }
            }
            return CommandResult.Fail("启动护屏失败：无法初始化系统监听");
        }

        bool windowShown = false;
        try
        {
            windowShown = _backend.ShowCountdownWindow(
                InitialCountdownSeconds,
                onCancel: () => HandleWindowCancel(currentGen));
        }
        catch (Exception ex)
        {
            _hostContext?.Logger?.LogError(ex, "显示倒计时浮窗异常");
        }

        if (!windowShown)
        {
            _hostContext?.Logger?.LogWarning("显示倒计时浮窗返回失败或当前处于非交互环境");
        }

        lock (_lock)
        {
            if (_generation != currentGen || _isStopped)
            {
                _backend.StopMonitoring();
                _backend.HideCountdownWindow();
                return CommandResult.Fail("护屏流程已被取消");
            }

            _phase = OledPhase.InitialCountdown;
            _remainingSeconds = InitialCountdownSeconds;
            _totalSeconds = InitialCountdownSeconds;
            _statusText = $"将在 {_remainingSeconds} 秒后关闭显示器";
            PublishCurrentState();

            var ticker = _tickerFactory();
            _currentTicker = ticker;
            ticker.Start(TimeSpan.FromSeconds(1), () => HandleTick(currentGen));
        }

        return CommandResult.Ok(message: "已启动护屏，5 秒后关闭显示器");
    }

    private CommandResult HandleCancelProtection()
    {
        lock (_lock)
        {
            if (_isStopped)
            {
                return CommandResult.Fail("插件已停止");
            }

            _generation++;
            DeactivateLocked();
            PublishCurrentState();
        }

        _backend.StopMonitoring();
        _backend.HideCountdownWindow();
        return CommandResult.Ok(message: "已取消护屏");
    }

    private void HandleTick(long generation)
    {
        bool needTurnOff = false;
        lock (_lock)
        {
            if (_generation != generation || _isStopped)
            {
                return;
            }

            if (_phase != OledPhase.InitialCountdown && _phase != OledPhase.WakeCountdown)
            {
                return;
            }

            _remainingSeconds--;

            if (_remainingSeconds > 0)
            {
                _statusText = _phase == OledPhase.InitialCountdown
                    ? $"将在 {_remainingSeconds} 秒后关闭显示器"
                    : $"唤醒再保护倒计时 {_remainingSeconds}s";

                _backend.UpdateCountdownWindow(_remainingSeconds);
                PublishCurrentState();
                return;
            }

            // Countdown reached 0 -> turn off screen
            needTurnOff = true;
            _currentTicker?.Stop();
            _currentTicker?.Dispose();
            _currentTicker = null;
        }

        if (needTurnOff)
        {
            _backend.HideCountdownWindow();

            bool turnedOff = false;
            try
            {
                turnedOff = _backend.TurnOffDisplay();
            }
            catch (Exception ex)
            {
                _hostContext?.Logger?.LogError(ex, "关闭显示器异常");
            }

            lock (_lock)
            {
                if (_generation != generation || _isStopped)
                {
                    return;
                }

                if (!turnedOff)
                {
                    _hostContext?.ReportFault("执行 SC_MONITORPOWER 关屏失败");
                    _generation++;
                    DeactivateLocked();
                    PublishCurrentState();
                    _backend.StopMonitoring();
                    return;
                }

                _phase = OledPhase.ScreenOff;
                _remainingSeconds = 0;
                _totalSeconds = 0;
                _statusText = "显示器已关闭，等待唤醒...";
                PublishCurrentState();
            }
        }
    }

    private void HandleDisplayPowerOn(long generation)
    {
        lock (_lock)
        {
            if (_generation != generation || _isStopped)
            {
                return;
            }

            // Dedup: only react when currently in ScreenOff phase
            if (_phase != OledPhase.ScreenOff)
            {
                return;
            }

            _phase = OledPhase.WakeCountdown;
            _remainingSeconds = WakeCountdownSeconds;
            _totalSeconds = WakeCountdownSeconds;
            _statusText = $"唤醒再保护倒计时 {_remainingSeconds}s";

            _currentTicker?.Stop();
            _currentTicker?.Dispose();
            var ticker = _tickerFactory();
            _currentTicker = ticker;
            ticker.Start(TimeSpan.FromSeconds(1), () => HandleTick(generation));

            PublishCurrentState();
        }

        _backend.ShowCountdownWindow(
            WakeCountdownSeconds,
            onCancel: () => HandleWindowCancel(generation));
    }

    private void HandleKeyDown(long generation)
    {
        lock (_lock)
        {
            if (_generation != generation || _isStopped)
            {
                return;
            }

            if (_phase == OledPhase.Idle)
            {
                return;
            }

            _generation++;
            DeactivateLocked();
            PublishCurrentState();
        }

        _backend.StopMonitoring();
        _backend.HideCountdownWindow();
    }

    private void HandleWindowCancel(long generation)
    {
        lock (_lock)
        {
            if (_generation != generation || _isStopped)
            {
                return;
            }

            if (_phase == OledPhase.Idle)
            {
                return;
            }

            _generation++;
            DeactivateLocked();
            PublishCurrentState();
        }

        _backend.StopMonitoring();
        _backend.HideCountdownWindow();
    }

    private void DeactivateLocked()
    {
        _currentTicker?.Stop();
        _currentTicker?.Dispose();
        _currentTicker = null;
        _phase = OledPhase.Idle;
        _remainingSeconds = 0;
        _totalSeconds = 0;
        _statusText = "未启用";
    }

    private void PublishCurrentState()
    {
        var state = new OledScreenSaverPluginState
        {
            Phase = _phase,
            IsActive = _phase != OledPhase.Idle,
            RemainingSeconds = _remainingSeconds,
            TotalSeconds = _totalSeconds,
            StatusText = _statusText
        };
        _hostContext?.PublishState(state);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _isStopped = true;
            _generation++;
            DeactivateLocked();
            PublishCurrentState();
        }

        try
        {
            _backend.Dispose();
        }
        catch (Exception ex)
        {
            _hostContext?.Logger?.LogError(ex, "释放 OLED 护屏后端异常");
        }

        return Task.CompletedTask;
    }
}
