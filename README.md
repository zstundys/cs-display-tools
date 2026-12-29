# DisplayRefreshRate

> **Have a dual-display PC setup — like a high-refresh desktop monitor at your desk and a 4K HDR TV across the room?**
> Every time you switch screens, you want each display to keep its own preferred refresh rate, color depth, and audio output:
> - **Desktop Mode:** full refresh rate (e.g. `360 Hz`) with audio automatically routed to your **desktop speakers**.
> - **TV Mode:** switch video to the **4K HDR TV**, route audio to **TV / HDMI**, and cap refresh rate & bit depth (e.g. `120 Hz · 10-bit`) so you stay comfortably within HDMI bandwidth and avoid 4K HDR audio dropouts.
>
> **DisplayRefreshRate** lives in your Windows system tray and switches **display + refresh rate + color depth + audio** with a single keyboard or controller shortcut — with a live bandwidth gauge so you can see exactly what your signal is using.

![Desktop Mode to TV Mode switching overview](screens/overview.jpg)

## Interface

![DisplayRefreshRate Settings UI](screens/demo.png)

## Features

- **Side-by-Side Display Profiles** - Auto-detects friendly monitor names, resolution, connector type (`DP` / `HDMI`), HDR state, and color format via Windows CCD API, caching profile metadata so standby displays stay populated
- **Preferred Refresh Rate Dropdowns** - Auto-detects supported progressive refresh rates per display (`Auto (Max)` or a specific rate such as `120 Hz` / `119 Hz`) and applies your preferred rate on startup, display switch, or hotkey without unnecessary HDMI resyncs
- **NVIDIA Color Depth Control (8 / 10 / 12-bit)** - Configures per-display output bit depth via NVAPI (`nvapi64.dll`), capped to each monitor's real EDID capabilities, with an interactive **Color Depth Guide** explaining 8-bit vs. 10-bit vs. 12-bit banding and HDMI bandwidth impact *(automatically hidden on non-NVIDIA GPUs)*
- **Live Signal Anatomy Bandwidth Gauge** - Real-time Gbps visualizer splitting each display mode into **Base 8-bit Video**, **Extra Color Depth (+10/12-bit)**, and **Timing / Link Overhead** (using live hardware pixel clock and blanking from Windows CCD), with connector-aware ceiling markers (`18G / 40G / 48G` HDMI, `25.9G / 52.2G` DP), Safe/Tight/DSC zones, DSC wire-rate readout, live-vs-preview hairline marker, and educational tooltips
- **Automatic Audio Switching** - Remembers your audio output device for each display mode via Windows Core Audio API, switches automatically on display toggle, and learns manual changes
- **Customizable Keyboard & Controller Shortcuts** - Rebindable global hotkeys plus background toggle combos for Xbox (XInput) and PlayStation (DualSense / DualSense Edge / DualShock 4) controllers
- **System Tray & Windows 11 UI** - Crisp DPI-independent tray icon showing live Hz, Fluent/Mica UI with light/dark theme support and Per-Monitor V2 DPI scaling, plus **Run on Startup** synced with Windows Startup Apps (`StartupApproved`)

## Keyboard Shortcuts

Defaults below — both can be customized or reset in the Settings window:

| Default Shortcut | Action |
|----------|--------|
| `Ctrl + Alt + F12` | Apply preferred refresh rate & color depth to active display |
| `Ctrl + Alt + F11` | Toggle between primary/external display + switch audio |

## Controller Shortcuts

Works passively in the background without conflicting with games, Steam Input, DSX, or DS4Windows:

| Shortcut | Action |
|----------|--------|
| `Back + Start` (Xbox / XInput) | Toggle between primary/external display + switch audio |
| `Share (Create) + Options` (PS5 DualSense / DualSense Edge / PS4 DualShock 4, USB & Bluetooth) | Toggle between primary/external display + switch audio |

## Installation

1. Download the latest release
2. Run `DisplayRefreshRate.exe`
3. (Optional) Enable **Run on Startup** in Settings

## Building from Source

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
# Debug build
dotnet build

# Release build (framework-dependent, smaller ~7 MB)
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish-small

# Release build (self-contained, ~150 MB, no runtime needed)
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Or use the included scripts:
- `build.bat` - Debug build
- `publish.bat` - Self-contained single-file (~150 MB, no .NET required)
- `publish-small.bat` - Framework-dependent single-file (~7 MB, requires .NET 8)
- `release.bat <version>` - Build + create GitHub release

## Configuration

Settings and cached display metadata are stored in `audio.ini` next to the executable:

```ini
[Audio]
Primary=Speakers (Razer Leviathan V2)
Secondary=Philips UHDTV (NVIDIA High Definition Audio)

[Display]
PrimaryMaxHz=0
ExternalMaxHz=120
PrimaryColorDepth=0
ExternalColorDepth=10

[Shortcuts]
SetMaxRefreshKey=F12
SetMaxRefreshModifiers=Control, Alt
ToggleDisplayKey=F11
ToggleDisplayModifiers=Control, Alt
```

- `PrimaryMaxHz` / `ExternalMaxHz` - Preferred refresh rate in Hz (`0` = Auto / highest available)
- `PrimaryColorDepth` / `ExternalColorDepth` - Preferred color depth in bpc (`0` = Auto / don't override, `8`, `10`, or `12`)
- Detected monitor names, supported refresh rates/color depths, resolution, connector type, color format, dynamic range, HDR state, and hardware blanking factors are cached automatically per display profile.

## How It Works

### Display Switching
Uses Windows' built-in `DisplaySwitch.exe` to toggle between:
- `/internal` - Primary display only
- `/external` - External display only

### Refresh Rate, Color Depth & Signal Telemetry
- Enumerates progressive display modes via `EnumDisplaySettingsW` and applies your preferred refresh rate before color depth (skipping redundant calls when already at target to avoid HDMI resyncs).
- Queries monitor names, connectors, active hardware pixel clock/blanking, and HDR state via the Windows CCD API (`QueryDisplayConfig` / `DisplayConfigGetDeviceInfo`), and parses monitor EDID capabilities to cap selectable color depths accurately.
- Queries and sets color depth (`8` / `10` / `12-bit`) and dynamic range via NVIDIA NVAPI (`NvAPI_Disp_ColorControl`).

### Audio Switching
Uses the Windows Core Audio API to:
1. Remember which audio device you use for each display mode
2. Automatically switch when displays change
3. Learn new preferences when you manually change audio output

## Requirements

- Windows 10/11
- .NET 8 Desktop Runtime (or use the self-contained build)
- NVIDIA GPU *(optional — required only for per-display Color Depth control)*

## License

MIT
