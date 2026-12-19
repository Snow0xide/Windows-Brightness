# WBrightness

**English** · [Italiano](README-it.md)

Adjust the brightness of each screen from the Windows tray, even on monitors that do not support it:
every screen gets a black, click-through window on top of everything, and the slider changes its opacity.

## Usage

Run `WBrightness.exe`. There is nothing to install: it needs Windows 11, or Windows 10 version 1903 or later.

- **Click the sun in the tray** to open the widget. Pick a screen and move the slider (the mouse wheel and arrow keys work too). Press Esc or click elsewhere to close it.
- **Right-click the sun** to set every screen back to 100% (*Riporta tutti gli schermi al 100%*), start with Windows (*Avvia con Windows*) or quit (*Esci*). The interface is in Italian.
- Windows 11 hides new icons behind the `^` arrow: drag the sun onto the taskbar to keep it visible. Running the exe again while it is already active also opens the widget.

The brightness of each screen is remembered. The minimum is 10%, so you never end up in complete darkness. When you quit, the screens go back to normal.

## Limits of the overlay

- The Start menu, notification center, lock screen and UAC prompts sit above any normal window, so they stay at full brightness.
- The mouse pointer is not dimmed.
- Games in *exclusive full screen* are not dimmed; borderless windowed games are.
- It darkens the picture, not the backlight, so the monitor uses the same power.

Screenshots and screen sharing keep their normal brightness (Windows 10 version 2004 or later). To include the dimming, run `WBrightness.exe --capturable`.

## Building

With the .NET SDK installed:

```
dotnet build src -c Release
```

The exe is created in `src\bin\Release\net48`. Settings are stored in `HKCU\Software\WBrightness`.
