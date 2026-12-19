using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using static WBrightness.Native;

namespace WBrightness;

/// <summary>Brightness of every screen, and the overlays that produce it.</summary>
internal sealed class BrightnessController : IDisposable
{
    /// <summary>Never fully black: there must always be a way to find the slider again.</summary>
    public const int Minimum = 10;
    public const int Maximum = 100;

    private sealed class Screen
    {
        public DisplayMonitor Monitor = null!;
        public Overlay Overlay = null!;
        public int Brightness;
    }

    private readonly bool _capturable;
    private readonly DispatcherTimer _guard;
    private readonly WinEventProc _onWinEvent; // Windows keeps a raw pointer: must not be collected.
    private readonly List<IntPtr> _hooks = new();
    private List<Screen> _screens = new();

    /// <summary>The flyout stays above the overlays, so it is readable at any brightness.</summary>
    public IntPtr FlyoutHandle { get; set; }

    public IReadOnlyList<DisplayMonitor> Monitors => _screens.Select(s => s.Monitor).ToList();

    public BrightnessController(bool capturable)
    {
        _capturable = capturable;
        _onWinEvent = OnWinEvent;
        _guard = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
        _guard.Tick += (_, _) => KeepOnTop();
    }

    /// <summary>Re-reads the connected monitors and gives each one its saved brightness.</summary>
    public void Refresh()
    {
        var old = _screens.ToDictionary(s => s.Monitor.Id, StringComparer.OrdinalIgnoreCase);
        var current = new List<Screen>();
        foreach (var monitor in DisplayMonitor.GetAll())
        {
            if (old.TryGetValue(monitor.Id, out var screen))
            {
                old.Remove(monitor.Id);
                screen.Monitor = monitor;
                screen.Overlay.SetBounds(monitor.Bounds);
            }
            else
            {
                screen = new Screen
                {
                    Monitor = monitor,
                    Overlay = new Overlay(monitor.Bounds, _capturable),
                    Brightness = Clamp(Settings.LoadBrightness(monitor.Id) ?? Maximum),
                };
            }
            current.Add(screen);
        }
        foreach (var gone in old.Values) gone.Overlay.Dispose();
        _screens = current;
        foreach (var screen in _screens) Apply(screen);
        UpdateGuard();
    }

    public int GetBrightness(string monitorId) => Find(monitorId)?.Brightness ?? Maximum;

    public void SetBrightness(string monitorId, int brightness)
    {
        var screen = Find(monitorId);
        brightness = Clamp(brightness);
        if (screen == null || screen.Brightness == brightness) return;
        screen.Brightness = brightness;
        Apply(screen);
        UpdateGuard();
        Settings.SaveBrightness(monitorId, brightness);
    }

    public void ResetAll()
    {
        foreach (var monitor in Monitors) SetBrightness(monitor.Id, Maximum);
    }

    /// <summary>Puts the overlays above every other window, right below the flyout if it is open.</summary>
    public void Raise()
    {
        bool flyoutOpen = FlyoutHandle != IntPtr.Zero && IsWindowVisible(FlyoutHandle);
        if (flyoutOpen)
            SetWindowPos(FlyoutHandle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        foreach (var screen in _screens.Where(s => s.Overlay.IsVisible))
            screen.Overlay.Raise(flyoutOpen ? FlyoutHandle : HWND_TOPMOST);
    }

    private Screen? Find(string id) =>
        _screens.FirstOrDefault(s => string.Equals(s.Monitor.Id, id, StringComparison.OrdinalIgnoreCase));

    private static int Clamp(int brightness) => Math.Max(Minimum, Math.Min(Maximum, brightness));

    private void Apply(Screen screen)
    {
        if (screen.Brightness >= Maximum)
        {
            screen.Overlay.Hide();
            return;
        }
        bool appearing = !screen.Overlay.IsVisible;
        screen.Overlay.Show(screen.Brightness, HWND_TOPMOST);
        if (appearing) Raise();
    }

    // ---- Staying on top ----
    // The taskbar, menus and other always-on-top windows climb over the overlays when they are used.
    // Events catch most of those cases at once, the timer catches the rest.

    private void UpdateGuard()
    {
        bool needed = _screens.Any(s => s.Overlay.IsVisible);
        if (needed == _guard.IsEnabled) return;
        if (needed)
        {
            foreach (uint ev in new[] { EVENT_SYSTEM_FOREGROUND, EVENT_OBJECT_SHOW, EVENT_OBJECT_UNCLOAKED })
                _hooks.Add(SetWinEventHook(ev, ev, IntPtr.Zero, _onWinEvent, 0, 0, WINEVENT_OUTOFCONTEXT));
            _guard.Start();
        }
        else
        {
            StopGuard();
        }
    }

    private void StopGuard()
    {
        _guard.Stop();
        foreach (IntPtr hook in _hooks.Where(h => h != IntPtr.Zero)) UnhookWinEvent(hook);
        _hooks.Clear();
    }

    private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return; // only whole windows, not their parts
        if (ev != EVENT_SYSTEM_FOREGROUND && (GetWindowLongW(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0) return;
        KeepOnTop();
    }

    private void KeepOnTop()
    {
        var own = new HashSet<IntPtr>(_screens.Select(s => s.Overlay.Handle)) { FlyoutHandle };
        if (_screens.Any(s => s.Overlay.IsVisible && (!s.Overlay.IsInPlace() || s.Overlay.IsCovered(own)))) Raise();
    }

    public void Dispose()
    {
        StopGuard();
        foreach (var screen in _screens) screen.Overlay.Dispose();
        _screens.Clear();
    }
}
