using System;
using System.Collections.Generic;
using static WBrightness.Native;

namespace WBrightness;

/// <summary>
/// A black window that covers one screen: the more opaque it is, the darker the screen looks.
/// Mouse, touch and keyboard go straight through it.
/// </summary>
internal sealed class Overlay : IDisposable
{
    private const string ClassName = "WBrightness.Overlay";
    private static readonly WndProc Proc = WindowProc; // Windows keeps a raw pointer: must never be collected.
    private static bool s_registered;

    private RECT _bounds;

    public IntPtr Handle { get; private set; }
    public bool IsVisible { get; private set; }

    /// <param name="capturable">True to make the dimming show up in screenshots and screen sharing.</param>
    public Overlay(RECT bounds, bool capturable)
    {
        if (!s_registered)
        {
            RegisterWindowClass(ClassName, Proc, GetStockObject(BLACK_BRUSH));
            s_registered = true;
        }

        _bounds = bounds;
        Handle = CreatePopupWindow(ClassName,
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, bounds);

        // Without this the taskbar takes a window as large as the screen for a full-screen app,
        // steps behind the other windows and silences notifications.
        SetPropW(Handle, "NonRudeHWND", new IntPtr(1));

        if (!capturable) SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); // Windows 10 2004+, otherwise no effect
    }

    /// <param name="insertAfter">Window to stay right below, or HWND_TOPMOST.</param>
    public void Show(int brightness, IntPtr insertAfter)
    {
        SetLayeredWindowAttributes(Handle, 0, AlphaFor(brightness), LWA_ALPHA);
        if (IsVisible) return;
        IsVisible = true;
        Place(insertAfter, SWP_SHOWWINDOW);
    }

    public void Hide()
    {
        if (!IsVisible) return;
        IsVisible = false;
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
            SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public void SetBounds(RECT bounds)
    {
        _bounds = bounds;
        if (!IsInPlace()) Place(IntPtr.Zero, SWP_NOZORDER);
    }

    public void Raise(IntPtr insertAfter) => Place(insertAfter, 0);

    /// <summary>Windows moves windows around by itself when screens come and go.</summary>
    public bool IsInPlace() => GetWindowRect(Handle, out RECT actual) && actual.SameAs(_bounds);

    /// <summary>True if a window that is not in <paramref name="ignored"/> is drawn over this overlay.</summary>
    public bool IsCovered(ICollection<IntPtr> ignored)
    {
        IntPtr hwnd = Handle;
        for (int i = 0; i < 2000; i++) // The order can change while walking it: never loop forever.
        {
            hwnd = GetWindow(hwnd, GW_HWNDPREV);
            if (hwnd == IntPtr.Zero) return false;
            if (!ignored.Contains(hwnd) && IsWindowVisible(hwnd)
                && GetWindowRect(hwnd, out RECT rect) && !rect.IsEmpty && rect.Intersects(_bounds)
                && !IsCloaked(hwnd)) return true;
        }
        return false;
    }

    public static byte AlphaFor(int brightness) => (byte)Math.Round(255 * (100 - brightness) / 100.0);

    private void Place(IntPtr insertAfter, uint flags) =>
        SetWindowPos(Handle, insertAfter, _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height,
            flags | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) => msg switch
    {
        WM_NCHITTEST => new IntPtr(HTTRANSPARENT),
        WM_MOUSEACTIVATE => new IntPtr(MA_NOACTIVATE),
        _ => DefWindowProcW(hwnd, msg, wParam, lParam),
    };

    public void Dispose()
    {
        if (Handle == IntPtr.Zero) return;
        DestroyWindow(Handle);
        Handle = IntPtr.Zero;
        IsVisible = false;
    }
}
