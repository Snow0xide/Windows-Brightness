using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace WBrightness;

/// <summary>Colours that follow the Windows light/dark mode and accent colour.</summary>
internal static class Theme
{
    /// <summary>The mode of the taskbar and its flyouts (not the one of the apps).</summary>
    public static bool IsLight
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int and not 0;
        }
    }

    public static Color Border => IsLight ? Rgb(0xD0D0D0) : Rgb(0x454545);

    public static void Apply(ResourceDictionary resources)
    {
        bool light = IsLight;
        Set("Background", light ? 0xF5F5F5 : 0x2B2B2B);
        Set("Text", light ? 0x1A1A1A : 0xFFFFFF);
        Set("TextSecondary", light ? 0x5C5C5C : 0xC8C8C8);
        Set("Tile", light ? 0xFFFFFF : 0x383838);
        Set("TileHover", light ? 0xEDEDED : 0x424242);
        Set("TileBorder", light ? 0xC4C4C4 : 0x5A5A5A);
        Set("Track", light ? 0x8A8A8A : 0x9A9A9A);
        Set("Thumb", light ? 0xFFFFFF : 0x454545);
        resources["BorderLine"] = Frozen(Border);
        resources["Accent"] = Frozen(Accent(light));

        void Set(string name, int rgb) => resources[name] = Frozen(Rgb(rgb));
    }

    /// <summary>The shade Windows 11 itself uses for sliders: lighter on dark, darker on light.</summary>
    private static Color Accent(bool light)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
        int offset = (light ? 4 : 1) * 4; // eight RGBA shades, from the lightest to the darkest
        return key?.GetValue("AccentPalette") is byte[] palette && palette.Length >= offset + 4
            ? Color.FromRgb(palette[offset], palette[offset + 1], palette[offset + 2])
            : Rgb(light ? 0x005FB8 : 0x60CDFF);
    }

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
