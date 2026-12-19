using System;
using System.Reflection;
using Microsoft.Win32;

namespace WBrightness;

/// <summary>Per-user settings, in HKCU\Software\WBrightness.</summary>
internal static class Settings
{
    private const string Root = @"Software\WBrightness";
    private const string BrightnessKey = Root + @"\Brightness";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string RunValue = "WBrightness";

    public static int? LoadBrightness(string monitorId) => Read(BrightnessKey, monitorId) as int?;

    public static void SaveBrightness(string monitorId, int brightness) => Write(BrightnessKey, monitorId, brightness);

    public static string? SelectedMonitor
    {
        get => Read(Root, nameof(SelectedMonitor)) as string;
        set { if (value != null) Write(Root, nameof(SelectedMonitor), value); }
    }

    /// <summary>True only the first time it is called for this user.</summary>
    public static bool TakeFirstRun()
    {
        if (Read(Root, "Welcomed") != null) return false;
        Write(Root, "Welcomed", 1);
        return true;
    }

    public static bool StartWithWindows
    {
        get
        {
            if (!string.Equals(Read(RunKey, RunValue) as string, RunCommand, StringComparison.OrdinalIgnoreCase)) return false;
            // Task Manager disables a startup app by writing an odd first byte here.
            return Read(RunApprovedKey, RunValue) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
        set
        {
            if (value) Write(RunKey, RunValue, RunCommand);
            else Delete(RunKey, RunValue);
            Delete(RunApprovedKey, RunValue);
        }
    }

    private static string RunCommand => "\"" + Assembly.GetExecutingAssembly().Location + "\"";

    private static object? Read(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name);
    }

    private static void Write(string path, string name, object value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value);
    }

    private static void Delete(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
