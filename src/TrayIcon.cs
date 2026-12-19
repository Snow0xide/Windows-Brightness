using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using static WBrightness.Native;

namespace WBrightness;

/// <summary>The icon in the notification area, plus the hidden window that receives its messages.</summary>
internal sealed class TrayIcon : IDisposable
{
    public const string HostClassName = "WBrightness.Host";
    public const string OpenMessageName = "WBrightness.Open";

    private const uint IconId = 1;
    private const uint TrayMessage = WM_APP + 1;
    private const uint CommandOpen = 1, CommandReset = 2, CommandStartup = 3, CommandExit = 4;

    private readonly WndProc _proc; // Windows keeps a raw pointer: must not be collected.
    private readonly IntPtr _host;
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly uint _openRequested = RegisterWindowMessageW(OpenMessageName);
    private readonly DispatcherTimer _retry;
    private IntPtr _icon;
    private bool _added;
    private int _lastKeySelect;

    /// <summary>The left button went down on the icon; <see cref="Clicked"/> follows when it is released.</summary>
    public event Action? Pressed;
    public event Action? Clicked;
    public event Action? KeyboardActivated;
    public event Action? OpenRequested;
    public event Action? ResetRequested;
    public event Action? ExitRequested;
    public event Action? DisplaysChanged;
    public event Action? ThemeChanged;

    public TrayIcon()
    {
        _proc = WindowProc;
        RegisterWindowClass(HostClassName, _proc, IntPtr.Zero);
        // A normal hidden window, not a message-only one: those do not receive broadcasts.
        _host = CreatePopupWindow(HostClassName, WS_EX_TOOLWINDOW, default);
        // Lets these two through even if the app is running as administrator.
        ChangeWindowMessageFilterEx(_host, _taskbarCreated, MSGFLT_ALLOW, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_host, _openRequested, MSGFLT_ALLOW, IntPtr.Zero);

        // Right after logon the taskbar may not be ready to take the icon yet.
        _retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _retry.Tick += (_, _) => Update();
        Update();
    }

    /// <summary>Adds the icon, or redraws it with the current theme and scaling.</summary>
    public void Update()
    {
        IntPtr previous = _icon;
        _icon = DrawIcon();

        var data = NewData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = _icon;
        data.szTip = "WBrightness";
        if (_added)
        {
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
        else
        {
            _added = Shell_NotifyIconW(NIM_ADD, ref data);
            if (_added)
            {
                data.uVersion = NOTIFYICON_VERSION_4;
                Shell_NotifyIconW(NIM_SETVERSION, ref data);
            }
        }
        _retry.IsEnabled = !_added;
        if (previous != IntPtr.Zero) DestroyIcon(previous);
    }

    public void ShowMessage(string title, string text)
    {
        var data = NewData();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = NIIF_INFO;
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    /// <summary>Centre of the icon on the screen, in physical pixels.</summary>
    public POINT GetPosition()
    {
        var id = new NOTIFYICONIDENTIFIER { cbSize = Marshal.SizeOf<NOTIFYICONIDENTIFIER>(), hWnd = _host, uID = IconId };
        if (Shell_NotifyIconGetRect(ref id, out RECT rect) >= 0 && !rect.IsEmpty) return rect.Center;
        if (GetWindowRect(FindWindowW("Shell_TrayWnd", null), out RECT bar)) return new POINT(bar.Right - 1, bar.Bottom - 1);
        return new POINT(0, 0);
    }

    private NOTIFYICONDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _host,
        uID = IconId,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == TrayMessage) OnTrayMessage((uint)(lParam.ToInt64() & 0xFFFF), wParam);
        else if (msg == _openRequested) OpenRequested?.Invoke();
        else if (msg == WM_DISPLAYCHANGE) DisplaysChanged?.Invoke();
        else if (msg == WM_SETTINGCHANGE && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet") ThemeChanged?.Invoke();
        else if (msg == _taskbarCreated)
        {
            _added = false; // Explorer restarted and forgot every icon.
            Update();
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void OnTrayMessage(uint ev, IntPtr position)
    {
        switch (ev)
        {
            // The second press of a double click is WM_LBUTTONDBLCLK, deliberately not reported as Pressed:
            // its click then opens the flyout again instead of closing it.
            case WM_LBUTTONDOWN: Pressed?.Invoke(); break;
            case NIN_SELECT: Clicked?.Invoke(); break;
            case NIN_KEYSELECT: // Enter sends it twice
                int now = Environment.TickCount;
                if (unchecked(now - _lastKeySelect) > 300 || _lastKeySelect == 0) KeyboardActivated?.Invoke();
                _lastKeySelect = now;
                break;
            case WM_CONTEXTMENU:
                long xy = position.ToInt64();
                ShowMenu((short)(xy & 0xFFFF), (short)((xy >> 16) & 0xFFFF));
                break;
        }
    }

    private void ShowMenu(int x, int y)
    {
        bool startup = Settings.StartWithWindows;
        IntPtr menu = CreatePopupMenu();
        AppendMenuW(menu, MF_STRING, new UIntPtr(CommandOpen), "Regola luminosità");
        AppendMenuW(menu, MF_STRING, new UIntPtr(CommandReset), "Riporta tutti gli schermi al 100%");
        AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING | (startup ? MF_CHECKED : 0), new UIntPtr(CommandStartup), "Avvia con Windows");
        AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING, new UIntPtr(CommandExit), "Esci");

        uint command = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int openedAt = Environment.TickCount;
            SetForegroundWindow(_host); // Otherwise the menu does not close when clicking elsewhere.
            command = (uint)TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, x, y, _host, IntPtr.Zero);
            // Closed at once and not by the user: the shell took the focus back (see FlyoutWindow.IsSettling).
            bool closedByShell = command == 0 && unchecked(Environment.TickCount - openedAt) < 300
                && !IsMouseButtonDown() && !IsEscapeDown();
            if (!closedByShell) break;
        }
        PostMessageW(_host, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);

        switch (command)
        {
            case CommandOpen: OpenRequested?.Invoke(); break;
            case CommandReset: ResetRequested?.Invoke(); break;
            case CommandStartup: Settings.StartWithWindows = !startup; break;
            case CommandExit: ExitRequested?.Invoke(); break;
        }
    }

    /// <summary>A sun, white or black depending on the taskbar, at the exact pixel size the taskbar wants.</summary>
    private static IntPtr DrawIcon()
    {
        IntPtr monitor = MonitorFromWindow(FindWindowW("Shell_TrayWnd", null), MONITOR_DEFAULTTOPRIMARY);
        int size = Math.Max(16, GetSystemMetricsForDpi(SM_CXSMICON, DpiOf(monitor)));
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(Theme.IsLight ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.White))
        using (var pen = new Pen(brush, size * 0.09f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float c = size / 2f, radius = size * 0.21f;
            g.FillEllipse(brush, c - radius, c - radius, radius * 2, radius * 2);
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4;
                float dx = (float)Math.Cos(angle) * size, dy = (float)Math.Sin(angle) * size;
                g.DrawLine(pen, c + dx * 0.34f, c + dy * 0.34f, c + dx * 0.43f, c + dy * 0.43f);
            }
        }
        return bitmap.GetHicon();
    }

    public void Dispose()
    {
        _retry.Stop();
        var data = NewData();
        Shell_NotifyIconW(NIM_DELETE, ref data);
        DestroyWindow(_host);
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _icon = IntPtr.Zero;
    }
}
