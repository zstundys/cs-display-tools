using System.Runtime.InteropServices;
using DisplayRefreshRate.Native;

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

    public sealed record DisplayTargetInfo(string Name, DisplayConnectorType Connector);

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

                var targetInfo = new DisplayTargetInfo(friendlyName, connector);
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

