using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static WBrightness.Native;

namespace WBrightness;

/// <summary>A screen of the Windows desktop, as it is connected right now.</summary>
internal sealed class DisplayMonitor
{
    /// <summary>Stable across restarts: identifies the physical monitor and the port it is on.</summary>
    public string Id { get; private set; } = "";
    public string Name { get; private set; } = "";
    public int Number { get; private set; }
    /// <summary>Physical pixels, in virtual desktop coordinates.</summary>
    public RECT Bounds { get; private set; }
    public bool IsPrimary { get; private set; }

    private string _gdiName = "";

    public static List<DisplayMonitor> GetAll()
    {
        var targets = QueryTargets();
        var monitors = new List<DisplayMonitor>();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            if (TryGetMonitorInfo(handle, out var info) && !info.rcMonitor.IsEmpty)
            {
                // A duplicated desktop is a single screen shown by several monitors.
                var shownBy = targets.Where(t => t.GdiName == info.szDevice).OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
                monitors.Add(new DisplayMonitor
                {
                    _gdiName = info.szDevice,
                    Id = shownBy.FirstOrDefault()?.Path ?? DevicePathOf(info.szDevice) ?? info.szDevice,
                    Name = shownBy.Count > 0 ? string.Join(" + ", shownBy.Select(t => t.Name)) : "Monitor",
                    Bounds = info.rcMonitor,
                    IsPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0,
                });
            }
            return true;
        }, IntPtr.Zero);

        monitors = monitors.OrderBy(m => GdiNumber(m._gdiName)).ThenBy(m => m._gdiName, StringComparer.Ordinal).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < monitors.Count; i++)
        {
            monitors[i].Number = i + 1;
            if (!seen.Add(monitors[i].Id)) seen.Add(monitors[i].Id += "|" + monitors[i]._gdiName);
        }
        return monitors;
    }

    /// <summary>"\\.\DISPLAY12" -> 12</summary>
    private static int GdiNumber(string gdiName)
    {
        string digits = new(gdiName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out int number) ? number : int.MaxValue;
    }

    private static string? DevicePathOf(string gdiName)
    {
        var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        return EnumDisplayDevicesW(gdiName, 0, ref device, EDD_GET_DEVICE_INTERFACE_NAME) && !string.IsNullOrEmpty(device.DeviceID)
            ? device.DeviceID
            : null;
    }

    private sealed class Target
    {
        public string GdiName = "", Path = "", Name = "";
    }

    private static List<Target> QueryTargets()
    {
        const int ERROR_INSUFFICIENT_BUFFER = 122;
        var result = new List<Target>();
        DISPLAYCONFIG_PATH_INFO[] paths;
        uint pathCount;
        int error;
        int attempts = 0;
        do // The configuration can change between the two calls.
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out uint modeCount) != 0) return result;
            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            error = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
        } while (error == ERROR_INSUFFICIENT_BUFFER && ++attempts < 5);
        if (error != 0) return result;

        foreach (var path in paths.Take((int)pathCount))
        {
            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME { viewGdiDeviceName = "" };
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            source.header.adapterId = path.sourceAdapterId;
            source.header.id = path.sourceId;

            var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME { monitorFriendlyDeviceName = "", monitorDevicePath = "" };
            target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            target.header.size = Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            target.header.adapterId = path.targetAdapterId;
            target.header.id = path.targetId;

            if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0) continue;
            if (string.IsNullOrEmpty(target.monitorDevicePath)) continue;

            result.Add(new Target
            {
                GdiName = source.viewGdiDeviceName,
                Path = target.monitorDevicePath,
                Name = !string.IsNullOrWhiteSpace(target.monitorFriendlyDeviceName) ? target.monitorFriendlyDeviceName.Trim()
                    : IsBuiltIn(target.outputTechnology) ? "Schermo integrato"
                    : "Monitor",
            });
        }
        return result;
    }

    /// <summary>INTERNAL, LVDS, DISPLAYPORT_EMBEDDED, UDI_EMBEDDED</summary>
    private static bool IsBuiltIn(uint outputTechnology) => outputTechnology is 0x80000000 or 6 or 11 or 13;
}
