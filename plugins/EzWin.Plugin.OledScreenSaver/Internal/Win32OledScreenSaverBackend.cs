using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace EzWin.Plugin.OledScreenSaver.Internal;

[SupportedOSPlatform("windows")]
public sealed class Win32OledScreenSaverBackend : IOledScreenSaverBackend
{
    private const uint WmQuit = 0x0012;
    private const uint WmClose = 0x0010;
    private const uint WmSetFont = 0x0030;
    private const uint WmInput = 0x00FF;
    private const uint WmCommand = 0x0111;
    private const uint WmSysCommand = 0x0112;
    private const uint WmPowerBroadcast = 0x0218;
    private const uint WmShowCountdown = 0x8001;
    private const uint WmHideCountdown = 0x8002;
    private const uint WmUpdateCountdown = 0x8003;
    private const int CancelButtonId = 1003;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    private static readonly Guid MonitorPowerOn = new("02731015-4510-4526-99E6-E5A17EBD1AEA");
    private static readonly uint RawInputDeviceSize = (uint)Marshal.SizeOf<RawInputDevice>();
    private static readonly uint RawInputSize = (uint)Marshal.SizeOf<RawKeyboardInput>();
    private static readonly uint RawInputHeaderSize = (uint)Marshal.SizeOf<RawInputHeader>();

    public const string WindowTitle = "EzWin OLED 护屏倒计时";
    public const string NoticeMessageText = "显示器即将关闭进入 OLED 护屏模式（按任意键盘按键可随时退出）";
    public const string CancelButtonText = "取消本次护屏";
    public static string FormatRemainingText(int seconds) => $"{seconds} 秒后关闭显示器";

    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private readonly WndProcDelegate _messageProc;
    private readonly WndProcDelegate _countdownProc;
    private uint _threadId;
    private IntPtr _messageWindow;
    private IntPtr _countdownWindow;
    private IntPtr _remainingLabel;
    private IntPtr _powerRegistration;
    private bool _keyboardRegistered;
    private Action? _keyDown;
    private Action? _displayOn;
    private Action? _cancel;
    private bool? _lastPowerOn;
    private int _disposed;

    public Win32OledScreenSaverBackend()
    {
        _messageProc = MessageWndProc;
        _countdownProc = CountdownWndProc;
        _thread = new Thread(RunMessageLoop) { IsBackground = true, Name = "EzWinOLED" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Task.Wait(TimeSpan.FromSeconds(2)) || !_ready.Task.Result)
        {
            Dispose();
            throw new InvalidOperationException("无法创建 OLED 护屏桌面窗口。");
        }
    }

    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn)
    {
        Volatile.Write(ref _keyDown, onKeyDown);
        Volatile.Write(ref _displayOn, onDisplayPowerOn);
        var keyboard = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 0x100, Target = _messageWindow }; // RIDEV_INPUTSINK
        _keyboardRegistered = RegisterRawInputDevices(ref keyboard, 1, RawInputDeviceSize);
        if (!_keyboardRegistered) return false;
        var setting = MonitorPowerOn;
        _powerRegistration = RegisterPowerSettingNotification(_messageWindow, ref setting, 0);
        return _powerRegistration != IntPtr.Zero;
    }

    public void StopMonitoring()
    {
        Interlocked.Exchange(ref _keyDown, null);
        Volatile.Write(ref _displayOn, null);
        if (_powerRegistration != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_powerRegistration);
            _powerRegistration = IntPtr.Zero;
        }
        if (_keyboardRegistered)
        {
            var keyboard = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 1 }; // RIDEV_REMOVE
            RegisterRawInputDevices(ref keyboard, 1, RawInputDeviceSize);
            _keyboardRegistered = false;
        }
    }

    public bool ShowCountdownWindow(int seconds, Action onCancel)
    {
        Volatile.Write(ref _cancel, onCancel);
        return SendMessageTimeoutW(_countdownWindow, WmShowCountdown, (IntPtr)seconds, IntPtr.Zero, 0x3, 500, out var shown) != IntPtr.Zero && shown != 0;
    }

    public void UpdateCountdownWindow(int remainingSeconds)
    {
        if (SendMessageTimeoutW(_countdownWindow, WmUpdateCountdown, (IntPtr)remainingSeconds, IntPtr.Zero, 0x3, 500, out var updated) == IntPtr.Zero || updated == 0)
            throw new InvalidOperationException("OLED 倒计时窗口已不可用。");
    }

    public void HideCountdownWindow()
    {
        Interlocked.Exchange(ref _cancel, null);
        if (SendMessageTimeoutW(_countdownWindow, WmHideCountdown, IntPtr.Zero, IntPtr.Zero, 0x3, 500, out _) == IntPtr.Zero)
            throw new InvalidOperationException("无法收起 OLED 倒计时窗口。");
    }

    public bool TurnOffDisplay() =>
        // DefWindowProc handles SC_MONITORPOWER for the desktop, not just the receiving window.
        SendMessageTimeoutW(_countdownWindow, WmSysCommand, (IntPtr)0xF170, (IntPtr)2, 0x3, 1000, out _) != IntPtr.Zero;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        StopMonitoring();
        Interlocked.Exchange(ref _cancel, null);
        if (_threadId != 0) PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void RunMessageLoop()
    {
        _threadId = GetCurrentThreadId();
        IntPtr instance = GetModuleHandleW(null);
        string messageClass = $"EzWinOLEDMessage_{Guid.NewGuid():N}";
        string countdownClass = $"EzWinOLEDCountdown_{Guid.NewGuid():N}";
        IntPtr font = IntPtr.Zero;
        try
        {
            SetThreadDpiAwarenessContext((IntPtr)(-4)); // per-monitor DPI aware
            if (!RegisterWindowClass(messageClass, instance, _messageProc, IntPtr.Zero) ||
                !RegisterWindowClass(countdownClass, instance, _countdownProc, (IntPtr)6)) return;

            _messageWindow = CreateWindowExW(0, messageClass, "", 0, 0, 0, 0, 0, (IntPtr)(-3), IntPtr.Zero, instance, IntPtr.Zero);
            if (_messageWindow == IntPtr.Zero) return;

            double scale = Math.Max(96u, GetDpiForSystem()) / 96d;
            int Px(int logical) => (int)Math.Round(logical * scale);
            int clientW = Px(420), clientH = Px(176);
            const uint windowStyle = 0x80000000 | 0x00C00000 | 0x00080000; // POPUP | CAPTION | SYSMENU
            const uint exStyle = 0x00000008 | 0x00000080 | 0x08000000; // TOPMOST | TOOLWINDOW | NOACTIVATE
            var rect = new Rect { Right = clientW, Bottom = clientH };
            if (!AdjustWindowRectEx(ref rect, windowStyle, false, exStyle)) return;
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            _countdownWindow = CreateWindowExW(exStyle, countdownClass, WindowTitle, windowStyle,
                Math.Max(0, (GetSystemMetrics(0) - width) / 2), Math.Max(0, (GetSystemMetrics(1) - height) / 2),
                width, height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (_countdownWindow == IntPtr.Zero) return;

            const uint childStyle = 0x40000000 | 0x10000000; // CHILD | VISIBLE
            IntPtr Child(string type, string text, uint style, int x, int y, int w, int h, int id = 0) =>
                CreateWindowExW(0, type, text, childStyle | style, Px(x), Px(y), Px(w), Px(h),
                    _countdownWindow, (IntPtr)id, instance, IntPtr.Zero);
            var notice = Child("STATIC", NoticeMessageText, 1, 16, 16, 388, 48);
            _remainingLabel = Child("STATIC", "", 1, 16, 68, 388, 32);
            var cancel = Child("BUTTON", CancelButtonText, 0, 140, 115, 140, 36, CancelButtonId);
            if (notice == IntPtr.Zero || _remainingLabel == IntPtr.Zero || cancel == IntPtr.Zero) return;

            font = CreateFontW(-Px(14), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Microsoft YaHei UI");
            IntPtr guiFont = font != IntPtr.Zero ? font : GetStockObject(17);
            SendMessageW(notice, WmSetFont, guiFont, (IntPtr)1);
            SendMessageW(_remainingLabel, WmSetFont, guiFont, (IntPtr)1);
            SendMessageW(cancel, WmSetFont, guiFont, (IntPtr)1);
            _ready.TrySetResult(true);

            while (Volatile.Read(ref _disposed) == 0 && GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (EntryPointNotFoundException ex)
        {
            System.Diagnostics.Trace.TraceError("OLED Win32 window API unavailable: {0}", ex.Message);
        }
        finally
        {
            if (_countdownWindow != IntPtr.Zero) DestroyWindow(_countdownWindow);
            if (font != IntPtr.Zero) DeleteObject(font);
            if (_messageWindow != IntPtr.Zero) DestroyWindow(_messageWindow);
            UnregisterClassW(countdownClass, instance);
            UnregisterClassW(messageClass, instance);
            _ready.TrySetResult(false);
        }
    }

    private static bool RegisterWindowClass(string name, IntPtr instance, WndProcDelegate proc, IntPtr background)
    {
        var windowClass = new WndClass
        {
            Size = (uint)Marshal.SizeOf<WndClass>(),
            Proc = Marshal.GetFunctionPointerForDelegate(proc),
            Instance = instance,
            Cursor = LoadCursorW(IntPtr.Zero, (IntPtr)32512), // IDC_ARROW
            Background = background,
            ClassName = name
        };
        return RegisterClassExW(ref windowClass) != 0;
    }

    private IntPtr MessageWndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmInput)
        {
            uint size = RawInputSize;
            uint received = GetRawInputData(lParam, 0x10000003, out var data, ref size, RawInputHeaderSize);
            if (received == RawInputSize && data.Header.Type == 1 && data.VirtualKey != 0xff &&
                (data.Flags & 1) == 0 && data.Message is 0x0100 or 0x0104)
            {
                // Consuming the callback suppresses repeat key-downs for this protection run.
                Queue(Interlocked.Exchange(ref _keyDown, null));
            }
        }
        else if (message == WmPowerBroadcast && (uint)wParam == 0x8013 && lParam != IntPtr.Zero &&
                 Marshal.PtrToStructure<Guid>(lParam) == MonitorPowerOn && Marshal.ReadInt32(lParam, 16) >= sizeof(uint))
        {
            bool on = Marshal.ReadInt32(lParam, 20) != 0;
            if (on && _lastPowerOn != true) Queue(Volatile.Read(ref _displayOn));
            _lastPowerOn = on;
            return (IntPtr)1;
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private IntPtr CountdownWndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WmShowCountdown:
                if (!SetWindowTextW(_remainingLabel, FormatRemainingText((int)wParam))) return IntPtr.Zero;
                ShowWindow(hwnd, SwShowNoActivate);
                return IsWindowVisible(hwnd) ? (IntPtr)1 : IntPtr.Zero;
            case WmUpdateCountdown:
                return SetWindowTextW(_remainingLabel, FormatRemainingText((int)wParam)) ? (IntPtr)1 : IntPtr.Zero;
            case WmHideCountdown:
                ShowWindow(hwnd, SwHide);
                return IntPtr.Zero;
            case WmCommand when (int)wParam == CancelButtonId: // BN_CLICKED
            case WmClose:
                ShowWindow(hwnd, SwHide);
                Queue(Interlocked.Exchange(ref _cancel, null));
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    // Window procedures never wait on plugin state, including while the command thread is sending a message.
    private static void Queue(Action? callback)
    {
        if (callback is not null) ThreadPool.UnsafeQueueUserWorkItem(static (Action action) => action(), callback, preferLocal: false);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Size, Style;
        public IntPtr Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Window;
        public uint Message;
        public IntPtr WParam, LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboardInput
    {
        public RawInputHeader Header;
        public ushort MakeCode, Flags, Reserved, VirtualKey;
        public uint Message, ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")] private static extern bool AdjustWindowRectEx(ref Rect rect, uint style, bool menu, uint exStyle);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr LoadCursorW(IntPtr instance, IntPtr resource);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern ushort RegisterClassExW(ref WndClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool UnregisterClassW(string className, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr CreateWindowExW(uint exStyle,
        string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetMessageW(out Msg message, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg message);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr DispatchMessageW(ref Msg message);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostThreadMessageW(uint threadId, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint message,
        IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool SetWindowTextW(IntPtr hwnd, string text);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(ref RawInputDevice devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr input, uint command, out RawKeyboardInput data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd, ref Guid setting, uint flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr objectHandle);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int type);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr CreateFontW(int height, int width, int escapement,
        int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint output, uint clip, uint quality, uint pitch, string face);
}
