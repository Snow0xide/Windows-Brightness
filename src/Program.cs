using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using static WBrightness.Native;

namespace WBrightness;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\WBrightness.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            OpenRunningInstance();
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var controller = new BrightnessController(capturable: args.Contains("--capturable"));
        using var tray = new TrayIcon();
        controller.Refresh();
        var flyout = new FlyoutWindow(controller);
        Connect(app, controller, tray, flyout);

        if (Settings.TakeFirstRun())
            tray.ShowMessage("WBrightness è attivo", "Clicca sul sole nella barra delle applicazioni per regolare la luminosità degli schermi.");

        app.Run();
        GC.KeepAlive(mutex);
    }

    private static void Connect(Application app, BrightnessController controller, TrayIcon tray, FlyoutWindow flyout)
    {
        bool closing = false; // whether the click in progress is meant to close the flyout
        tray.Pressed += () => closing = flyout.IsOpen || flyout.ClosedJustNow;
        tray.Clicked += () =>
        {
            if (closing) flyout.CloseFlyout();
            else flyout.Open(tray.GetPosition());
            closing = false;
        };
        tray.KeyboardActivated += () => flyout.Open(tray.GetPosition());
        tray.OpenRequested += () => flyout.Open(tray.GetPosition());
        tray.ResetRequested += controller.ResetAll;
        tray.ExitRequested += app.Shutdown;
        tray.ThemeChanged += () =>
        {
            flyout.ApplyTheme();
            tray.Update();
        };

        // When a monitor is plugged, unplugged or resized, act at once and again when Windows has settled.
        var settled = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        settled.Tick += (_, _) =>
        {
            settled.Stop();
            UpdateDisplays();
        };
        tray.DisplaysChanged += () =>
        {
            UpdateDisplays();
            settled.Stop();
            settled.Start();
        };

        void UpdateDisplays()
        {
            controller.Refresh();
            flyout.Reload();
            tray.Update();
        }
    }

    /// <summary>Starting the app again opens the flyout of the copy that is already running.</summary>
    private static void OpenRunningInstance()
    {
        for (int i = 0; i < 20; i++) // The other copy may still be starting.
        {
            IntPtr host = FindWindowW(TrayIcon.HostClassName, null);
            if (host != IntPtr.Zero)
            {
                GetWindowThreadProcessId(host, out uint processId);
                AllowSetForegroundWindow(processId);
                PostMessageW(host, RegisterWindowMessageW(TrayIcon.OpenMessageName), IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Thread.Sleep(100);
        }
    }
}
