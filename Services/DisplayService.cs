using System.Runtime.InteropServices;
using DisplayRefreshRate.Native;
using Microsoft.Win32;

namespace DisplayRefreshRate.Services;

public class DisplayService
{
    private const uint DM_INTERLACED = 0x00000002;

    private bool _isPrimaryDisplayOnly = true;
    private volatile DisplayMode _currentMode = DisplayMode.Primary;

    /// <summary>
    /// Sets the display to the preferred refresh rate (or highest available if preferredHz is 0)
    /// for the current resolution.
    /// </summary>
    /// <param name="deviceName">Optional device name (null for primary)</param>
    /// <param name="preferredHz">Preferred refresh rate in Hz (0 for highest available)</param>
    public bool SetPreferredRefreshRate(string? deviceName = null, int preferredHz = 0)
    {
        var modes = GetMatchingModes(deviceName, out var current);
        if (modes.Count == 0)
            return false;

        int upperLimit = preferredHz > 0 ? preferredHz : int.MaxValue;

        NativeMethods.DEVMODE? bestMode = null;
        int bestHz = 0;

        foreach (var mode in modes)
        {
            int hz = (int)mode.dmDisplayFrequency;
            if (hz > upperLimit)
                continue;

            if (hz > bestHz ||
                (hz == bestHz && bestMode.HasValue &&
                 mode.dmDisplayFixedOutput == current.dmDisplayFixedOutput &&
                 bestMode.Value.dmDisplayFixedOutput != current.dmDisplayFixedOutput))
            {
                bestHz = hz;
                bestMode = mode;
            }
        }

        if (!bestMode.HasValue || bestHz == 0)
            return false;

        // Already running at the target refresh rate — skip to avoid unnecessary HDMI resync
        if ((int)current.dmDisplayFrequency == bestHz)
            return true;

        var modeToApply = bestMode.Value;
        int result = NativeMethods.ChangeDisplaySettingsExW(deviceName, ref modeToApply, IntPtr.Zero, 0, IntPtr.Zero);
        if (result != NativeMethods.DISP_CHANGE_SUCCESSFUL)
        {
            System.Windows.MessageBox.Show("Failed to apply refresh rate.", "DisplayRefreshRate",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Sets the display to the maximum available refresh rate within the optional limit.
    /// </summary>
    public void SetMaxRefreshRate(string? deviceName = null, int maxHzLimit = 0)
    {
        SetPreferredRefreshRate(deviceName, maxHzLimit);
    }

    /// <summary>
    /// Gets all unique supported refresh rates (in Hz) for the current display's resolution,
    /// sorted from highest to lowest.
    /// </summary>
    public List<int> GetAvailableRefreshRates(string? deviceName = null)
    {
        var modes = GetMatchingModes(deviceName, out _);
        return modes
            .Select(m => (int)m.dmDisplayFrequency)
            .Distinct()
            .OrderByDescending(hz => hz)
            .ToList();
    }

    /// <summary>
    /// Toggles between primary and external display using DisplaySwitch.exe.
    /// </summary>
    public void TogglePrimarySecondaryDisplay()
    {
        bool switchingToExternal = _isPrimaryDisplayOnly;
        string args = switchingToExternal ? "/external" : "/internal";

        IntPtr result = NativeMethods.ShellExecuteW(IntPtr.Zero, "open", "DisplaySwitch.exe", args, null, NativeMethods.SW_HIDE);

        if ((long)result <= 32)
        {
            System.Windows.MessageBox.Show("Failed to launch DisplaySwitch.exe.", "DisplayRefreshRate",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return;
        }

        _currentMode = switchingToExternal ? DisplayMode.Secondary : DisplayMode.Primary;
        _isPrimaryDisplayOnly = !_isPrimaryDisplayOnly;
    }

    /// <summary>
    /// Gets the current display mode (Primary or Secondary).
    /// </summary>
    public DisplayMode GetCurrentMode() => _currentMode;

    /// <summary>
    /// Returns true if currently showing only the primary display.
    /// </summary>
    public bool IsPrimaryDisplayOnly() => _isPrimaryDisplayOnly;

    /// <summary>
    /// Gets the current display refresh rate in Hz.
    /// </summary>
    public int GetCurrentRefreshRate(string? deviceName = null)
    {
        var devMode = new NativeMethods.DEVMODE();
        devMode.dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODE>();

        if (NativeMethods.EnumDisplaySettingsW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref devMode))
        {
            return (int)devMode.dmDisplayFrequency;
        }
        return 0;
    }

    /// <summary>
    /// Gets the current active display resolution (width, height).
    /// </summary>
    public (int Width, int Height) GetCurrentResolution(string? deviceName = null)
    {
        var devMode = new NativeMethods.DEVMODE();
        devMode.dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODE>();

        if (NativeMethods.EnumDisplaySettingsW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref devMode))
        {
            return ((int)devMode.dmPelsWidth, (int)devMode.dmPelsHeight);
        }
        return (0, 0);
    }

    /// <summary>
    /// Gets the target refresh rate that would be selected for the current resolution given a preferred Hz limit.
    /// </summary>
    public int GetTargetRefreshRate(string? deviceName = null, int preferredHz = 0)
    {
        var rates = GetAvailableRefreshRates(deviceName);
        if (rates.Count == 0)
            return 0;

        int upperLimit = preferredHz > 0 ? preferredHz : int.MaxValue;
        return rates.FirstOrDefault(hz => hz <= upperLimit);
    }

    /// <summary>
    /// Gets the maximum available refresh rate for the current resolution.
    /// </summary>
    public int GetMaxRefreshRate(string? deviceName = null, int maxHzLimit = 0)
    {
        return GetTargetRefreshRate(deviceName, maxHzLimit);
    }

    public sealed record DisplayTargetInfo(string Name, DisplayConnectorType Connector, int MaxEdidColorDepthBpc = 0);

    public sealed record ActiveSignalTelemetry(
        double PixelClockMHz,
        double BlankingFactor,
        int TotalWidth,
        int TotalHeight,
        bool HdrEnabled,
        int BitsPerColorChannel,
        string ColorFormat);

    /// <summary>
    /// Reads live hardware timing (pixel clock, total/active blanking ratio) and Windows HDR / color info
    /// for the primary active display via Windows CCD API.
    /// </summary>
    public ActiveSignalTelemetry GetActiveSignalTelemetry()
    {
        try
        {
            if (NativeMethods.GetDisplayConfigBufferSizes(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    out uint pathCount,
                    out uint modeCount) != 0 || pathCount == 0)
            {
                return new ActiveSignalTelemetry(0, 0, 0, 0, false, 0, "RGB");
            }

            var paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

            if (NativeMethods.QueryDisplayConfig(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    ref pathCount,
                    paths,
                    ref modeCount,
                    modes,
                    IntPtr.Zero) != 0)
            {
                return new ActiveSignalTelemetry(0, 0, 0, 0, false, 0, "RGB");
            }

            var primaryPath = paths[0];
            double pixelClockMHz = 0;
            double blankingFactor = 0;
            int totalW = 0;
            int totalH = 0;

            uint targetModeIdx = primaryPath.targetInfo.modeInfoIdx;
            if (targetModeIdx < modeCount &&
                modes[targetModeIdx].infoType == NativeMethods.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
            {
                var sig = modes[targetModeIdx].targetSignalInfo;
                if (sig.pixelRate > 0)
                {
                    pixelClockMHz = sig.pixelRate / 1_000_000.0;
                }

                if (sig.activeSize.cx > 0 && sig.activeSize.cy > 0 &&
                    sig.totalSize.cx >= sig.activeSize.cx && sig.totalSize.cy >= sig.activeSize.cy)
                {
                    totalW = (int)sig.totalSize.cx;
                    totalH = (int)sig.totalSize.cy;
                    double ratio = (sig.totalSize.cx * (double)sig.totalSize.cy) /
                                   (sig.activeSize.cx * (double)sig.activeSize.cy);
                    if (ratio >= 1.0 && ratio <= 1.65)
                    {
                        blankingFactor = ratio;
                    }
                }
            }

            bool hdrEnabled = false;
            int ccdBpc = 0;
            string ccdFormat = "RGB";

            var advColor = new NativeMethods.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
            {
                header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,
                    size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(),
                    adapterId = primaryPath.targetInfo.adapterId,
                    id = primaryPath.targetInfo.id
                }
            };

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref advColor) == 0)
            {
                hdrEnabled = (advColor.value & 0x02) != 0;
                ccdBpc = (int)advColor.bitsPerColorChannel;
                ccdFormat = advColor.colorEncoding switch
                {
                    0 => "RGB",
                    1 => "YCbCr 4:4:4",
                    2 => "YCbCr 4:2:2",
                    3 => "YCbCr 4:2:0",
                    _ => "RGB"
                };
            }

            return new ActiveSignalTelemetry(pixelClockMHz, blankingFactor, totalW, totalH, hdrEnabled, ccdBpc, ccdFormat);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GetActiveSignalTelemetry error: {ex.Message}");
            return new ActiveSignalTelemetry(0, 0, 0, 0, false, 0, "RGB");
        }
    }

    /// <summary>
    /// Queries connected monitor friendly names and connector types via the Windows CCD API.
    /// Returns info for the currently active display and the other connected display (if available).
    /// </summary>
    public (DisplayTargetInfo Active, DisplayTargetInfo Other) GetDisplayTargets()
    {
        var empty = new DisplayTargetInfo(string.Empty, DisplayConnectorType.Unknown);

        try
        {
            if (NativeMethods.GetDisplayConfigBufferSizes(
                    NativeMethods.QDC_ALL_PATHS,
                    out uint pathCount,
                    out uint modeCount) != 0 || pathCount == 0)
            {
                return (empty, empty);
            }

            var paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

            if (NativeMethods.QueryDisplayConfig(
                    NativeMethods.QDC_ALL_PATHS,
                    ref pathCount,
                    paths,
                    ref modeCount,
                    modes,
                    IntPtr.Zero) != 0)
            {
                return (empty, empty);
            }

            // Aggregate active state per unique physical target (adapterId + targetId)
            var targets = new Dictionary<(uint LowPart, int HighPart, uint TargetId), (NativeMethods.LUID AdapterId, uint TargetId, bool IsActive, uint OutputTech)>();
            var targetOrder = new List<(uint LowPart, int HighPart, uint TargetId)>();

            for (int i = 0; i < pathCount; i++)
            {
                var path = paths[i];
                if (!path.targetInfo.targetAvailable)
                    continue;

                var key = (path.targetInfo.adapterId.LowPart, path.targetInfo.adapterId.HighPart, path.targetInfo.id);
                bool isActive = (path.flags & NativeMethods.DISPLAYCONFIG_PATH_ACTIVE) != 0;

                if (targets.TryGetValue(key, out var existing))
                {
                    if (isActive && !existing.IsActive)
                    {
                        targets[key] = (existing.AdapterId, existing.TargetId, true, existing.OutputTech);
                    }
                }
                else
                {
                    targets[key] = (path.targetInfo.adapterId, path.targetInfo.id, isActive, path.targetInfo.outputTechnology);
                    targetOrder.Add(key);
                }
            }

            var activeTargets = new List<DisplayTargetInfo>();
            var inactiveTargets = new List<DisplayTargetInfo>();

            foreach (var key in targetOrder)
            {
                var info = targets[key];
                var request = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME
                {
                    header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                        size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                        adapterId = info.AdapterId,
                        id = info.TargetId
                    }
                };

                if (NativeMethods.DisplayConfigGetDeviceInfo(ref request) != 0)
                    continue;

                var connector = MapOutputTechnology(info.OutputTech);
                string friendlyName = request.monitorFriendlyDeviceName?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(friendlyName) && connector == DisplayConnectorType.Internal)
                {
                    friendlyName = "Internal Display";
                }

                if (string.IsNullOrEmpty(friendlyName))
                    continue;

                var targetInfo = new DisplayTargetInfo(
                    friendlyName,
                    connector,
                    ReadEdidMaxColorDepth(request.monitorDevicePath));
                if (info.IsActive)
                    activeTargets.Add(targetInfo);
                else
                    inactiveTargets.Add(targetInfo);
            }

            var active = activeTargets.FirstOrDefault() ?? empty;
            var other = inactiveTargets.FirstOrDefault()
                ?? activeTargets.Skip(1).FirstOrDefault()
                ?? empty;

            return (active, other);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GetDisplayTargets error: {ex.Message}");
            return (empty, empty);
        }
    }

    /// <summary>
    /// Queries connected monitor friendly names via the Windows CCD API.
    /// </summary>
    public (string ActiveName, string OtherName) GetDisplayNames()
    {
        var (active, other) = GetDisplayTargets();
        return (active.Name, other.Name);
    }

    private static DisplayConnectorType MapOutputTechnology(uint outputTechnology) => outputTechnology switch
    {
        5 => DisplayConnectorType.Hdmi,                       // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI
        10 => DisplayConnectorType.DisplayPort,               // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL
        11 or 0x80000000 => DisplayConnectorType.Internal,    // DISPLAYPORT_EMBEDDED or INTERNAL
        _ => DisplayConnectorType.Unknown
    };

    /// <summary>
    /// Reads the monitor's EDID from the Windows Registry via its CCD monitorDevicePath
    /// and extracts the maximum supported color bit depth (8, 10, or 12 bpc).
    /// Returns 0 if the EDID cannot be read or does not declare a bit depth.
    /// </summary>
    private static int ReadEdidMaxColorDepth(string? monitorDevicePath)
    {
        if (string.IsNullOrWhiteSpace(monitorDevicePath))
            return 0;

        try
        {
            // monitorDevicePath format: \\?\DISPLAY#<HardwareId>#<InstanceId>#{guid}
            var parts = monitorDevicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                return 0;

            string subKeyPath = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters";
            using var key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            if (key?.GetValue("EDID") is not byte[] edid || edid.Length < 128)
                return 0;

            return ParseEdidMaxColorDepth(edid);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ReadEdidMaxColorDepth error: {ex.Message}");
            return 0;
        }
    }

    private static int ParseEdidMaxColorDepth(byte[] edid)
    {
        int maxBpc = 0;

        // 1. Base EDID 1.4+ Video Input Definition (byte 20):
        //    Bit 7 = 1 (Digital), Bits 6..4 = Color Bit Depth
        byte inputDef = edid[20];
        if ((inputDef & 0x80) != 0)
        {
            int bpcCode = (inputDef >> 4) & 0x07;
            int baseBpc = bpcCode switch
            {
                1 => 6,
                2 => 8,
                3 => 10,
                4 => 12,
                5 => 12, // 14-bit capped to standard 12-bit PC option
                6 => 12, // 16-bit capped to standard 12-bit PC option
                _ => 0
            };
            maxBpc = Math.Max(maxBpc, baseBpc);
        }

        // 2. CEA-861 Extension Blocks (128-byte blocks after base EDID) for HDMI Deep Color
        for (int blockOffset = 128; blockOffset + 128 <= edid.Length; blockOffset += 128)
        {
            if (edid[blockOffset] != 0x02) // CEA-861 tag
                continue;

            int dtdOffset = edid[blockOffset + 2];
            int dataEnd = Math.Min(blockOffset + dtdOffset, blockOffset + 128);
            int pos = blockOffset + 4;

            while (pos < dataEnd)
            {
                byte header = edid[pos];
                int tag = (header >> 5) & 0x07;
                int len = header & 0x1F;
                if (pos + 1 + len > dataEnd)
                    break;

                if (tag == 3 && len >= 6) // Vendor-Specific Data Block
                {
                    // HDMI 1.4 VSDB IEEE OUI: 0x000C03 (little-endian: 03 0C 00)
                    if (edid[pos + 1] == 0x03 && edid[pos + 2] == 0x0C && edid[pos + 3] == 0x00)
                    {
                        byte flags = edid[pos + 6];
                        if ((flags & 0x20) != 0) maxBpc = Math.Max(maxBpc, 12);      // DC_36bit
                        else if ((flags & 0x10) != 0) maxBpc = Math.Max(maxBpc, 10); // DC_30bit
                    }
                    // HDMI 2.0 HF-VSDB IEEE OUI: 0xC45DD8 (little-endian: D8 5D C4)
                    else if (len >= 7 && edid[pos + 1] == 0xD8 && edid[pos + 2] == 0x5D && edid[pos + 3] == 0xC4)
                    {
                        byte dc420 = edid[pos + 7];
                        if ((dc420 & 0x02) != 0) maxBpc = Math.Max(maxBpc, 12);      // DC_36bit_420
                        else if ((dc420 & 0x01) != 0) maxBpc = Math.Max(maxBpc, 10); // DC_30bit_420
                    }
                }

                pos += 1 + len;
            }
        }

        return maxBpc;
    }

    /// <summary>
    /// Converts a monitor's maximum EDID color depth into the list of selectable standard bit depths.
    /// </summary>
    public static List<int> BuildColorDepthListFromMax(int maxBpc)
    {
        if (maxBpc <= 0)
            return new List<int>();

        int[] standard = [12, 10, 8];
        return standard.Where(b => b <= maxBpc).ToList();
    }

    private static List<NativeMethods.DEVMODE> GetMatchingModes(string? deviceName, out NativeMethods.DEVMODE current)
    {
        current = new NativeMethods.DEVMODE();
        current.dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODE>();
        if (!NativeMethods.EnumDisplaySettingsW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref current))
            return new List<NativeMethods.DEVMODE>();

        uint targetWidth = current.dmPelsWidth;
        uint targetHeight = current.dmPelsHeight;
        uint targetBpp = current.dmBitsPerPel;
        uint targetOrientation = current.dmDisplayOrientation;

        var allMatching = new List<NativeMethods.DEVMODE>();
        var devMode = new NativeMethods.DEVMODE();
        devMode.dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODE>();

        int modeNum = 0;
        while (NativeMethods.EnumDisplaySettingsW(deviceName, modeNum++, ref devMode))
        {
            if (devMode.dmPelsWidth == targetWidth &&
                devMode.dmPelsHeight == targetHeight &&
                (targetBpp == 0 || devMode.dmBitsPerPel == targetBpp) &&
                devMode.dmDisplayOrientation == targetOrientation &&
                devMode.dmDisplayFrequency > 1)
            {
                allMatching.Add(devMode);
            }
        }

        // Prefer progressive modes unless the display is currently interlaced or only interlaced modes exist
        bool currentIsInterlaced = (current.dmDisplayFlags & DM_INTERLACED) != 0;
        if (!currentIsInterlaced)
        {
            var progressive = allMatching.Where(m => (m.dmDisplayFlags & DM_INTERLACED) == 0).ToList();
            if (progressive.Count > 0)
                return progressive;
        }

        return allMatching;
    }
}

