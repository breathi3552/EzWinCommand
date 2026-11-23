using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace EzWin.Plugin.OledScreenSaver.Internal;

[SupportedOSPlatform("windows")]
public sealed class Win32OledScreenSaverBackend : IOledScreenSaverBackend
{
    private const int HWND_MESSAGE = -3;
    private const int HWND_BROADCAST = 0xFFFF;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_SYSCOMMAND = 0x0112;
    private const uint WM_INPUT = 0x00FF;
    private const uint WM_POWERBROADCAST = 0x0218;

    private const uint WM_APP = 0x8000;
    private const uint WM_SHOW_COUNTDOWN = WM_APP + 1;
    private const uint WM_HIDE_COUNTDOWN = WM_APP + 2;
    private const uint WM_UPDATE_COUNTDOWN = WM_APP + 3;

    private const int SC_MONITORPOWER = 0xF170;
    private const int MONITOR_POWER_OFF = 2;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    private const uint PBT_POWERSETTINGCHANGE = 0x8013;
    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEMOUSE = 0;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 0x0001;
    private const ushort RI_KEY_E0 = 0x0002;
    private const ushort RI_KEY_E1 = 0x0004;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_SYSKEYDOWN = 0x0104;

    public const string WindowTitle = "EzWin OLED 护屏倒计时";
    public const string NoticeMessageText = "显示器即将关闭进入 OLED 护屏模式（按任意键盘按键可随时退出）";
    public const string CancelButtonText = "取消本次护屏";
    public static string FormatRemainingText(int seconds) => $"{seconds} 秒后关闭显示器";

    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const uint WM_SETFONT = 0x0030;
    private const int DEFAULT_GUI_FONT = 17;

    private const int BN_CLICKED = 0;
    private const int CANCEL_BUTTON_ID = 1003;
    private const int MESSAGE_CONTROL_ID = 1001;
    private const int VALUE_CONTROL_ID = 1002;

    private static readonly Guid GUID_MONITOR_POWER_ON = new("02731015-4510-4526-99E6-E5A17EBD1AEA");

    private readonly object _syncLock = new();
    private readonly HashSet<ulong> _pressedKeys = new();
    private readonly ManualResetEventSlim _readyEvent = new(false);

    private Thread? _messageLoopThread;
    private uint _threadId;
    private IntPtr _hInstance;
    private IntPtr _msgHwnd;
    private IntPtr _countdownHwnd;
    private IntPtr _msgControlHwnd;
    private IntPtr _valControlHwnd;
    private IntPtr _cancelBtnHwnd;
    private IntPtr _hPowerNotify;

    private WndProcDelegate? _msgWndProc;
    private WndProcDelegate? _countdownWndProc;

    private Action? _onKeyDown;
    private Action? _onDisplayPowerOn;
    private Action? _onCancel;
    private bool _isMonitoring;
    private bool _isDisposed;

    public Win32OledScreenSaverBackend()
    {
        _messageLoopThread = new Thread(RunMessageLoop)
        {
            IsBackground = true,
            Name = "EzWinOledSTAThread"
        };
        _messageLoopThread.SetApartmentState(ApartmentState.STA);
        _messageLoopThread.Start();

        if (!_readyEvent.Wait(TimeSpan.FromSeconds(5)))
        {
            throw new InvalidOperationException("Win32 OLED 护屏消息循环线程初始化超时");
        }
    }

    public bool StartMonitoring(Action onKeyDown, Action onDisplayPowerOn)
    {
        lock (_syncLock)
        {
            if (_isDisposed || _msgHwnd == IntPtr.Zero)
            {
                return false;
            }

            _onKeyDown = onKeyDown;
            _onDisplayPowerOn = onDisplayPowerOn;
            _pressedKeys.Clear();
            _isMonitoring = true;

            // Register Raw Input device for Keyboard only (eliminating high-frequency mouse WM_INPUT)
            var devices = new RAWINPUTDEVICE[1];
            devices[0] = new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x06, // Keyboard
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = _msgHwnd
            };

            bool rawInputRegistered = RegisterRawInputDevices(
                devices,
                (uint)devices.Length,
                (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

            // Register Power Setting Notification
            var guid = GUID_MONITOR_POWER_ON;
            _hPowerNotify = RegisterPowerSettingNotification(
                _msgHwnd,
                ref guid,
                DEVICE_NOTIFY_WINDOW_HANDLE);

            return rawInputRegistered && _hPowerNotify != IntPtr.Zero;
        }
    }

    public void StopMonitoring()
    {
        lock (_syncLock)
        {
            _isMonitoring = false;
            _onKeyDown = null;
            _onDisplayPowerOn = null;
            _pressedKeys.Clear();

            if (_hPowerNotify != IntPtr.Zero)
            {
                UnregisterPowerSettingNotification(_hPowerNotify);
                _hPowerNotify = IntPtr.Zero;
            }

            if (_msgHwnd != IntPtr.Zero)
            {
                var devices = new RAWINPUTDEVICE[1];
                devices[0] = new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x06,
                    dwFlags = RIDEV_REMOVE,
                    hwndTarget = IntPtr.Zero
                };
                RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
        }
    }

    public bool ShowCountdownWindow(int seconds, Action onCancel)
    {
        lock (_syncLock)
        {
            if (_isDisposed || _countdownHwnd == IntPtr.Zero)
            {
                return false;
            }

            _onCancel = onCancel;
            SendMessageW(_countdownHwnd, WM_SHOW_COUNTDOWN, (IntPtr)seconds, IntPtr.Zero);
            return true;
        }
    }

    public void UpdateCountdownWindow(int remainingSeconds)
    {
        lock (_syncLock)
        {
            if (_isDisposed || _countdownHwnd == IntPtr.Zero)
            {
                return;
            }

            PostMessageW(_countdownHwnd, WM_UPDATE_COUNTDOWN, (IntPtr)remainingSeconds, IntPtr.Zero);
        }
    }

    public void HideCountdownWindow()
    {
        lock (_syncLock)
        {
            if (_isDisposed || _countdownHwnd == IntPtr.Zero)
            {
                return;
            }

            _onCancel = null;
            PostMessageW(_countdownHwnd, WM_HIDE_COUNTDOWN, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public bool TurnOffDisplay()
    {
        try
        {
            IntPtr result = SendMessageTimeoutW(
                (IntPtr)HWND_BROADCAST,
                WM_SYSCOMMAND,
                (IntPtr)SC_MONITORPOWER,
                (IntPtr)MONITOR_POWER_OFF,
                SMTO_ABORTIFHUNG,
                1000,
                out _);
            return result != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
        }

        StopMonitoring();
        HideCountdownWindow();

        if (_threadId != 0)
        {
            PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        if (_messageLoopThread != null && _messageLoopThread != Thread.CurrentThread)
        {
            _messageLoopThread.Join(3000);
            _messageLoopThread = null;
        }

        _readyEvent.Dispose();
    }

    private void RunMessageLoop()
    {
        try
        {
            SetThreadDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        }
        catch { }

        _threadId = GetCurrentThreadId();
        _hInstance = GetModuleHandleW(null);
        string msgClassName = $"EzWinOledMsg_{Guid.NewGuid():N}";
        string countdownClassName = $"EzWinOledCountdown_{Guid.NewGuid():N}";

        _msgWndProc = MsgWndProc;
        _countdownWndProc = CountdownWndProc;

        var msgClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_msgWndProc),
            hInstance = _hInstance,
            lpszClassName = msgClassName
        };
        RegisterClassExW(ref msgClass);

        var countdownClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_countdownWndProc),
            hInstance = _hInstance,
            lpszClassName = countdownClassName,
            hbrBackground = (IntPtr)(6) // COLOR_WINDOW + 1
        };
        RegisterClassExW(ref countdownClass);

        // Create message-only window
        _msgHwnd = CreateWindowExW(
            0,
            msgClassName,
            "EzWinOledMsgWindow",
            0,
            0, 0, 0, 0,
            (IntPtr)HWND_MESSAGE,
            IntPtr.Zero,
            _hInstance,
            IntPtr.Zero);

        // High-DPI scaling: query system DPI and scale layout and font
        uint dpi = 96;
        try
        {
            dpi = GetDpiForSystem();
        }
        catch
        {
            dpi = 96;
        }
        if (dpi == 0) dpi = 96;
        double scale = dpi / 96.0;

        int clientW = (int)Math.Round(420 * scale);
        int clientH = (int)Math.Round(200 * scale);

        uint windowStyle = 0x80000000 | 0x00C00000 | 0x00080000; // WS_POPUP | WS_CAPTION | WS_SYSMENU
        uint exStyle = 0x00000008 | 0x00000080 | WS_EX_NOACTIVATE; // WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE

        var rect = new RECT { left = 0, top = 0, right = clientW, bottom = clientH };
        AdjustWindowRectEx(ref rect, windowStyle, false, exStyle);
        int width = rect.right - rect.left;
        int height = rect.bottom - rect.top;

        int screenWidth = GetSystemMetrics(0);
        int screenHeight = GetSystemMetrics(1);
        int x = Math.Max(0, (screenWidth - width) / 2);
        int y = Math.Max(0, (screenHeight - height) / 2);

        _countdownHwnd = CreateWindowExW(
            exStyle,
            countdownClassName,
            WindowTitle,
            windowStyle,
            x, y, width, height,
            IntPtr.Zero,
            IntPtr.Zero,
            _hInstance,
            IntPtr.Zero);
        uint childStyle = 0x40000000 | 0x10000000; // WS_CHILD | WS_VISIBLE

        int marginX = (int)Math.Round(16 * scale);
        int contentW = clientW - (marginX * 2);
        int msgY = (int)Math.Round(16 * scale);
        int msgH = (int)Math.Round(48 * scale);
        int valY = (int)Math.Round(68 * scale);
        int valH = (int)Math.Round(32 * scale);
        int btnW = (int)Math.Round(140 * scale);
        int btnH = (int)Math.Round(36 * scale);
        int btnX = (clientW - btnW) / 2;
        int btnY = (int)Math.Round(115 * scale);
        _msgControlHwnd = CreateWindowExW(
            0,
            "STATIC",
            NoticeMessageText,
            childStyle | 0x00000001, // SS_CENTER
            marginX, msgY, contentW, msgH,
            _countdownHwnd,
            (IntPtr)MESSAGE_CONTROL_ID,
            _hInstance,
            IntPtr.Zero);

        _valControlHwnd = CreateWindowExW(
            0,
            "STATIC",
            FormatRemainingText(0),
            childStyle | 0x00000001, // SS_CENTER
            marginX, valY, contentW, valH,
            _countdownHwnd,
            (IntPtr)VALUE_CONTROL_ID,
            _hInstance,
            IntPtr.Zero);

        _cancelBtnHwnd = CreateWindowExW(
            0,
            "BUTTON",
            CancelButtonText,
            childStyle,
            btnX, btnY, btnW, btnH,
            _countdownHwnd,
            (IntPtr)CANCEL_BUTTON_ID,
            _hInstance,
            IntPtr.Zero);

        IntPtr hCreatedFont = IntPtr.Zero;
        try
        {
            int fontHeight = (int)Math.Round(-14 * scale);
            try
            {
                hCreatedFont = CreateFontW(
                    fontHeight, 0, 0, 0, 400 /* FW_NORMAL */, 0, 0, 0,
                    1 /* DEFAULT_CHARSET */, 0, 0, 0, 0, "Microsoft YaHei UI");
            }
            catch { }

            IntPtr hFontToApply = hCreatedFont != IntPtr.Zero ? hCreatedFont : GetStockObject(DEFAULT_GUI_FONT);

            if (hFontToApply != IntPtr.Zero)
            {
                SendMessageW(_msgControlHwnd, WM_SETFONT, hFontToApply, (IntPtr)1);
                SendMessageW(_valControlHwnd, WM_SETFONT, hFontToApply, (IntPtr)1);
                SendMessageW(_cancelBtnHwnd, WM_SETFONT, hFontToApply, (IntPtr)1);
            }
        }
        catch
        {
            // Fall back to system default font if GDI stock object query fails
        }
        _readyEvent.Set();

        while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        // Cleanup
        if (_countdownHwnd != IntPtr.Zero)
        {
            DestroyWindow(_countdownHwnd);
            _countdownHwnd = IntPtr.Zero;
        }

        if (hCreatedFont != IntPtr.Zero)
        {
            DeleteObject(hCreatedFont);
            hCreatedFont = IntPtr.Zero;
        }
        if (_msgHwnd != IntPtr.Zero)
        {
            DestroyWindow(_msgHwnd);
            _msgHwnd = IntPtr.Zero;
        }

        UnregisterClassW(msgClassName, _hInstance);
        UnregisterClassW(countdownClassName, _hInstance);
    }

    private IntPtr MsgWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_INPUT)
        {
            HandleRawInput(lParam);
            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        if (msg == WM_POWERBROADCAST && (uint)wParam == PBT_POWERSETTINGCHANGE)
        {
            HandlePowerSettingChange(lParam);
            return (IntPtr)1;
        }

        if (msg == WM_CLOSE)
        {
            DestroyWindow(hWnd);
            return IntPtr.Zero;
        }

        if (msg == WM_DESTROY)
        {
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private IntPtr CountdownWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_SHOW_COUNTDOWN:
                int seconds = Math.Max(1, (int)wParam);
                SetWindowTextW(_msgControlHwnd, NoticeMessageText);
                SetWindowTextW(_valControlHwnd, FormatRemainingText(seconds));
                ShowWindow(hWnd, SW_SHOWNOACTIVATE);
                UpdateWindow(hWnd);
                return (IntPtr)1;

            case WM_HIDE_COUNTDOWN:
                ShowWindow(hWnd, SW_HIDE);
                return (IntPtr)1;

            case WM_UPDATE_COUNTDOWN:
                int remaining = Math.Max(0, (int)wParam);
                SetWindowTextW(_valControlHwnd, FormatRemainingText(remaining));
                return (IntPtr)1;

            case WM_COMMAND:
                int controlId = (int)wParam & 0xFFFF;
                int notifyCode = ((int)wParam >> 16) & 0xFFFF;
                if (controlId == CANCEL_BUTTON_ID && notifyCode == BN_CLICKED)
                {
                    Action? cancel = _onCancel;
                    _onCancel = null;
                    ShowWindow(hWnd, SW_HIDE);
                    cancel?.Invoke();
                    return IntPtr.Zero;
                }
                break;

            case WM_CLOSE:
                Action? closeCancel = _onCancel;
                _onCancel = null;
                ShowWindow(hWnd, SW_HIDE);
                closeCancel?.Invoke();
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HandleRawInput(IntPtr hRawInput)
    {
        uint size = 0;
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();

        uint res = GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (res == uint.MaxValue || size < headerSize)
        {
            return;
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            res = GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, headerSize);
            if (res == uint.MaxValue || res < headerSize)
            {
                return;
            }

            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (header.dwType != RIM_TYPEKEYBOARD)
            {
                // Mouse or other devices ignored!
                return;
            }

            int keyboardOffset = (int)headerSize;
            if (size < keyboardOffset + Marshal.SizeOf<RAWKEYBOARD>())
            {
                return;
            }

            var keyboard = Marshal.PtrToStructure<RAWKEYBOARD>(buffer + keyboardOffset);
            ulong keyId = ((ulong)keyboard.MakeCode << 32) | ((ulong)keyboard.VKey << 16) | (ushort)(keyboard.Flags & (RI_KEY_E0 | RI_KEY_E1));

            lock (_syncLock)
            {
                if (!_isMonitoring)
                {
                    return;
                }

                if ((keyboard.Flags & RI_KEY_BREAK) != 0)
                {
                    _pressedKeys.Remove(keyId);
                    return;
                }

                if (keyboard.Message != WM_KEYDOWN && keyboard.Message != WM_SYSKEYDOWN)
                {
                    return;
                }

                // Dedup repeat key down (long press)
                if (!_pressedKeys.Add(keyId))
                {
                    return;
                }
            }

            _onKeyDown?.Invoke();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void HandlePowerSettingChange(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
            if (setting.PowerSetting == GUID_MONITOR_POWER_ON && setting.DataLength >= 1 && setting.Data != 0)
            {
                lock (_syncLock)
                {
                    if (!_isMonitoring)
                    {
                        return;
                    }
                }

                _onDisplayPowerOn?.Invoke();
            }
        }
        catch
        {
            // Ignore corrupted power setting payload
        }
    }

    // Win32 P/Invoke declarations
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AdjustWindowRectEx(ref RECT lpRect, uint dwStyle, bool bMenu, uint dwExStyle);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW([In] ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern sbyte GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage([In] ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW([In] ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr GetStockObject(int fnObject);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(
        IntPtr hRecipient,
        ref Guid powerSettingGuid,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(
        int nHeight, int nWidth, int nEscapement, int nOrientation,
        int fnWeight, uint fdwItalic, uint fdwUnderline, uint fdwStrikeOut,
        uint fdwCharSet, uint fdwOutputPrecision, uint fdwClipPrecision,
        uint fdwQuality, uint fdwPitchAndFamily, string lpszFace);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out nuint lpdwResult);
}
