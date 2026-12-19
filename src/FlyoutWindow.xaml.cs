using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using static WBrightness.Native;

namespace WBrightness;

/// <summary>The panel that opens from the tray icon: a map of the screens and one brightness slider.</summary>
internal partial class FlyoutWindow : Window
{
    private const double MapWidth = 308, MapHeight = 130;
    private const double EdgeMargin = 12;
    private const int SettleMilliseconds = 500;

    private readonly BrightnessController _controller;
    private readonly IntPtr _hwnd;
    private bool _updating;
    private int _wheel;
    private readonly DispatcherTimer _focusWatch;
    private long? _openedAt, _closedAt;
    private IntPtr _otherForeground;
    private POINT _anchor;

    public FlyoutWindow(BrightnessController controller)
    {
        _controller = controller;
        InitializeComponent();
        Slider.Minimum = BrightnessController.Minimum;
        Slider.Maximum = BrightnessController.Maximum;

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        controller.FlyoutHandle = _hwnd;
        SetWindowLongW(_hwnd, GWL_EXSTYLE, GetWindowLongW(_hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW); // not in Alt+Tab
        int round = DWMWCP_ROUND;
        bool rounded = DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int)) == 0;
        Frame.BorderThickness = new Thickness(rounded ? 0 : 1); // Windows 11 draws the border, Windows 10 does not
        ApplyTheme();

        _focusWatch = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        _focusWatch.Tick += (_, _) => WatchFocus();
    }

    public bool IsOpen => IsVisible;

    /// <summary>
    /// Pressing the tray icon takes the focus away and closes the flyout before the click arrives:
    /// this tells that click "close" apart from "open".
    /// </summary>
    public bool ClosedJustNow => IsWithin(_closedAt, 250);

    private static bool IsWithin(long? timestamp, int milliseconds) =>
        timestamp is { } start && (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency < milliseconds;

    public void ApplyTheme()
    {
        Theme.Apply(Resources);
        var c = Theme.Border;
        int colorRef = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(_hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
    }

    /// <param name="anchor">Centre of the tray icon, in physical pixels.</param>
    public void Open(POINT anchor)
    {
        _anchor = anchor;
        LoadMonitors();

        if (!IsVisible) Cloak(true); // Hidden until the first frame is drawn, otherwise it flashes empty.
        // Enter the right monitor first, so WPF picks up its scaling before the size is measured.
        TryGetMonitorInfo(MonitorFromPoint(anchor, MONITOR_DEFAULTTONEAREST), out var info);
        SetWindowPos(_hwnd, IntPtr.Zero, info.rcWork.Left, info.rcWork.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        Show();
        MoveNextToTray();
        _controller.Raise();
        _openedAt = Stopwatch.GetTimestamp();
        _otherForeground = IntPtr.Zero;
        _focusWatch.Start();
        Activate();
        SetForegroundWindow(_hwnd);
        Slider.Focus();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => Cloak(false)));
    }

    public void CloseFlyout()
    {
        if (!IsVisible) return;
        _focusWatch.Stop();
        Slider.ReleaseMouseCapture();
        Hide();
    }

    /// <summary>Call after the monitors or their brightness changed from outside.</summary>
    public void Reload()
    {
        if (!IsVisible) return;
        LoadMonitors();
        MoveNextToTray();
    }

    // ---- Content ----

    private MonitorTile? Selected => Map.SelectedItem as MonitorTile;

    private void LoadMonitors()
    {
        string? selectedId = Settings.SelectedMonitor;
        var monitors = _controller.Monitors;
        if (monitors.Count == 0) return;

        // Same arrangement as in the Windows display settings, scaled down.
        double left = monitors.Min(m => m.Bounds.Left), top = monitors.Min(m => m.Bounds.Top);
        double width = monitors.Max(m => m.Bounds.Right) - left, height = monitors.Max(m => m.Bounds.Bottom) - top;
        double scale = Math.Min(MapWidth / width, MapHeight / height);

        var tiles = monitors.Select(m => new MonitorTile(m)
        {
            Left = (m.Bounds.Left - left) * scale,
            Top = (m.Bounds.Top - top) * scale,
            Width = m.Bounds.Width * scale,
            Height = m.Bounds.Height * scale,
            Brightness = _controller.GetBrightness(m.Id),
        }).ToList();

        _updating = true;
        Map.Width = width * scale;
        Map.Height = height * scale;
        Map.ItemsSource = tiles;
        Map.SelectedItem = tiles.FirstOrDefault(t => string.Equals(t.Monitor.Id, selectedId, StringComparison.OrdinalIgnoreCase))
            ?? tiles.FirstOrDefault(t => t.Monitor.IsPrimary)
            ?? tiles[0];
        _updating = false;
        ShowSelected();
    }

    private void ShowSelected()
    {
        if (Selected is not { } tile) return;
        var m = tile.Monitor;
        MonitorName.Text = m.Name;
        MonitorDetails.Text = $"Schermo {m.Number} · {m.Bounds.Width} × {m.Bounds.Height}" + (m.IsPrimary ? " · Principale" : "");
        Percent.Text = tile.Percent;
        _updating = true;
        Slider.Value = tile.Brightness;
        _updating = false;
    }

    private void OnMonitorSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (Selected is not { } tile)
        {
            // Ctrl+click deselects: one screen must always stay selected.
            if (e.RemovedItems.Count > 0) Map.SelectedItem = e.RemovedItems[0];
            return;
        }
        Settings.SelectedMonitor = tile.Monitor.Id;
        ShowSelected();
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || Selected is not { } tile) return;
        tile.Brightness = (int)Math.Round(e.NewValue);
        Percent.Text = tile.Percent;
        _controller.SetBrightness(tile.Monitor.Id, tile.Brightness);
    }

    // ---- Input ----

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        const int DeltaPerPercent = Mouse.MouseWheelDeltaForOneLine / 5; // one notch = 5%
        _wheel += e.Delta;
        int steps = _wheel / DeltaPerPercent;
        _wheel -= steps * DeltaPerPercent;
        if (steps != 0) Slider.Value += steps; // the slider clamps it
        e.Handled = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseFlyout();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (IsVisible && !IsSettling) CloseBecauseFocusLeft();
    }

    // ---- Focus ----

    /// <summary>
    /// When the icon is clicked in the hidden icons panel of Windows 11, the shell can take the focus back
    /// right after the flyout has got it. Nobody has clicked elsewhere, so that must not close the flyout.
    /// </summary>
    private bool IsSettling => IsWithin(_openedAt, SettleMilliseconds) && !IsMouseButtonDown();

    private void CloseBecauseFocusLeft()
    {
        _closedAt = Stopwatch.GetTimestamp();
        CloseFlyout();
    }

    /// <summary>Runs while the flyout is open, for when it does not have the focus and so cannot lose it.</summary>
    private void WatchFocus()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == _hwnd || foreground == IntPtr.Zero) return;
        if (IsSettling)
        {
            SetForegroundWindow(_hwnd);
            return;
        }

        // Windows can refuse the focus. Then close on a click outside or when the user changes window.
        if (_otherForeground == IntPtr.Zero) _otherForeground = foreground;
        bool clickedOutside = IsMouseButtonDown() && GetCursorPos(out POINT pointer)
            && GetWindowRect(_hwnd, out RECT window) && !window.Contains(pointer);
        if (clickedOutside || foreground != _otherForeground) CloseBecauseFocusLeft();
    }

    protected override void OnClosing(CancelEventArgs e) // Alt+F4; ignored while the app is shutting down
    {
        e.Cancel = true;
        CloseFlyout();
        base.OnClosing(e);
    }

    // ---- Position ----

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        DwmSetWindowAttribute(_hwnd, DWMWA_CLOAK, ref value, sizeof(int));
    }

    private void MoveNextToTray()
    {
        UpdateLayout();
        IntPtr monitor = MonitorFromPoint(_anchor, MONITOR_DEFAULTTONEAREST);
        if (!TryGetMonitorInfo(monitor, out var info) || !GetWindowRect(_hwnd, out RECT window)) return;

        RECT? taskbar = null;
        IntPtr tray = FindWindowW("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST) == monitor && GetWindowRect(tray, out RECT bar))
            taskbar = bar;

        int margin = (int)Math.Round(EdgeMargin * DpiOf(monitor) / 96);
        POINT p = Place(info.rcMonitor, info.rcWork, taskbar, _anchor, window.Width, window.Height, margin);
        SetWindowPos(_hwnd, IntPtr.Zero, p.X, p.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Next to the taskbar, whichever side it is on, centred on the tray icon as far as it fits.</summary>
    internal static POINT Place(RECT monitor, RECT work, RECT? taskbar, POINT anchor, int width, int height, int margin)
    {
        RECT area = work;
        bool vertical = false, atStart = false;
        if (taskbar is { } bar)
        {
            // An auto-hiding taskbar is not excluded from the work area: leave room for it anyway.
            vertical = bar.Height > bar.Width;
            if (vertical)
            {
                atStart = bar.Center.X < monitor.Center.X;
                if (atStart) area.Left = Math.Max(area.Left, monitor.Left + bar.Width);
                else area.Right = Math.Min(area.Right, monitor.Right - bar.Width);
            }
            else
            {
                atStart = bar.Center.Y < monitor.Center.Y;
                if (atStart) area.Top = Math.Max(area.Top, monitor.Top + bar.Height);
                else area.Bottom = Math.Min(area.Bottom, monitor.Bottom - bar.Height);
            }
        }

        int minX = area.Left + margin, maxX = area.Right - margin - width;
        int minY = area.Top + margin, maxY = area.Bottom - margin - height;
        int x = vertical ? (atStart ? minX : maxX) : anchor.X - width / 2;
        int y = vertical ? anchor.Y - height / 2 : (atStart ? minY : maxY);
        return new POINT(Math.Max(minX, Math.Min(maxX, x)), Math.Max(minY, Math.Min(maxY, y)));
    }
}

/// <summary>One screen as drawn in the map.</summary>
internal sealed class MonitorTile : INotifyPropertyChanged
{
    private int _brightness;

    public MonitorTile(DisplayMonitor monitor) => Monitor = monitor;

    public DisplayMonitor Monitor { get; }
    public int Number => Monitor.Number;
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }

    public int Brightness
    {
        get => _brightness;
        set
        {
            if (_brightness == value) return;
            _brightness = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Percent)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccessibleName)));
        }
    }

    public string Percent => _brightness + "%";
    public string AccessibleName => $"Schermo {Number}, {Monitor.Name}, {Percent}";

    public event PropertyChangedEventHandler? PropertyChanged;
}
