---
description: Architecture, Win32/WPF/NVAPI/EDID invariants, and Git conventions for DisplayRefreshRate
---

# DisplayRefreshRate Rules

## Repository & Deployment Layout
- `core.autocrlf=true` can cause files with LF line endings to show as modified in `git status` with no content diff. Always check `git diff --stat` before staging and commit only files with real changes.
- The live tray app runs from `publish-small/DisplayRefreshRate.exe` alongside the user's persisted `publish-small/audio.ini`. Never delete or overwrite `publish-small/audio.ini`.

## WPF + WinForms Hybrid Guardrails
- **Per-Monitor V2 DPI:** Never rely on `<ApplicationHighDpiMode>` in `DisplayRefreshRate.csproj` (WinForms-only, ignored by WPF). Keep `PerMonitorV2` declared in `app.manifest` (`<ApplicationManifest>app.manifest</ApplicationManifest>` with `<NoWarn>$(NoWarn);WFAC010</NoWarn>`), and override `OnDpiChanged` for custom canvas/gauge visuals.
- **GDI+ Icon Drawing:** In `TrayService.CreateCustomIcon` (and any `System.Drawing.Bitmap` rendering), explicitly lock `bitmap.SetResolution(96f, 96f)` and construct `Font` with `GraphicsUnit.Pixel`. Default `GraphicsUnit.Point` scales with monitor DPI under `PerMonitorV2` and clips icon text.
- **Ambiguous Types:** Because both `UseWPF` and `UseWindowsForms` are enabled, fully qualify ambiguous types (e.g., `System.Windows.Shapes.Rectangle`, `System.Windows.Media.Brushes`, `System.Windows.Controls.ComboBox`, `System.Windows.Application`).
- **UI Loading Guards:** Always guard programmatic control initialization in `MainWindow` (e.g., `_isLoadingDevices`, `_isLoadingRefreshRates`, `_isLoadingColorDepths`, `_isLoadingSettings`) so opening Settings never fires change handlers or writes settings/registry keys.

## Display, NVAPI, INI & Input Invariants
- **Single-Active-Display Caching:** `DisplaySwitch.exe /internal` and `/external` leave only one display active at a time. Cache per-profile display metadata (available Hz, friendly name, resolution, connector, color format, dynamic range, HDR, blanking factor, supported color depths) in `audio.ini` so standby cards stay populated. Never invent capabilities for disconnected/unknown displays.
- **EDID Color-Depth Capping:** `NvAPI_Disp_ColorControl(IS_SUPPORTED_COLOR)` checks GPU capability rather than physical panel limits. Always cap selectable color depths using the monitor's EDID maximum bpc (Base EDID byte 20 + CEA-861 HDMI VSDB/HF-VSDB) and restrict valid values to `8`, `10`, or `12`.
- **Avoid Redundant HDMI Resyncs:** Compare live vs. target refresh rate and color depth before calling `ChangeDisplaySettingsExW` or `NvAPI_Disp_ColorControl(SET)`. When applying both, apply refresh rate *before* color depth so mode changes do not reset bpc.
- **Win32 INI Buffer Safety:** Never reuse a `char[]` across `GetPrivateProfileStringW` calls with `.TrimEnd('\0')` (stale tail characters past the first null terminator corrupt subsequent reads). Always read INI values via `SettingsService.ReadIni()` using the exact returned character length.
- **Windows Startup Registry Sync:** `TrayService.IsRunOnStartupEnabled()` must validate that the `HKCU\...\CurrentVersion\Run` target executable exists on disk **and** is not disabled in `HKCU\...\Explorer\StartupApproved\Run` (bit 0 of byte 0 set = disabled). `SetRunOnStartup()` must update/clean `StartupApproved\Run` alongside `Run`.
- **Sony DualSense Raw Input HID:** Windows HID pads 10-byte Bluetooth simple `0x01` reports to 78 bytes, while USB full `0x01` reports are strictly 64 bytes. Distinguish USB vs. Bluetooth by `reportSize == 64` (never `>= 64`), and share the trigger cooldown lock with XInput to prevent double-toggles when DSX/DS4Windows/Steam Input is active.
