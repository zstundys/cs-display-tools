using System.Globalization;
using System.IO;
using System.Windows.Input;
using DisplayRefreshRate.Native;

namespace DisplayRefreshRate.Services;

public class SettingsService
{
    private readonly object _lock = new();
    private string _configPath = string.Empty;
    private bool _loaded = false;

    public string PrimaryDevice { get; set; } = string.Empty;
    public string SecondaryDevice { get; set; } = string.Empty;

    /// <summary>
    /// Preferred refresh rate for primary display (0 = Auto / highest available).
    /// </summary>
    public int PrimaryMaxHz { get; set; } = 0;

    /// <summary>
    /// Preferred refresh rate for external display (0 = Auto / highest available). Default 119Hz for 12-bit HDR color support.
    /// </summary>
    public int ExternalMaxHz { get; set; } = 119;

    /// <summary>
    /// Cached supported refresh rates detected on the primary display (descending order).
    /// </summary>
    public List<int> PrimaryAvailableHz { get; set; } = new();

    /// <summary>
    /// Cached supported refresh rates detected on the external display (descending order).
    /// </summary>
    public List<int> ExternalAvailableHz { get; set; } = new();

    /// <summary>
    /// Cached friendly monitor name for the primary display.
    /// </summary>
    public string PrimaryDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Cached friendly monitor name for the external display.
    /// </summary>
    public string ExternalDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Preferred color depth in bpc for primary display (0 = Auto / don't override, 8, 10, 12).
    /// </summary>
    public int PrimaryColorDepth { get; set; } = 0;

    /// <summary>
    /// Preferred color depth in bpc for external display (0 = Auto / don't override, 8, 10, 12).
    /// </summary>
    public int ExternalColorDepth { get; set; } = 0;

    /// <summary>
    /// Cached supported color depths (bpc) detected on the primary display.
    /// </summary>
    public List<int> PrimaryAvailableColorDepths { get; set; } = new();

    /// <summary>
    /// Cached supported color depths (bpc) detected on the external display.
    /// </summary>
    public List<int> ExternalAvailableColorDepths { get; set; } = new();

    public string PrimaryResolution { get; set; } = string.Empty;
    public string ExternalResolution { get; set; } = string.Empty;

    public DisplayConnectorType PrimaryConnector { get; set; } = DisplayConnectorType.Unknown;
    public DisplayConnectorType ExternalConnector { get; set; } = DisplayConnectorType.Unknown;

    public string PrimaryColorFormat { get; set; } = "RGB";
    public string ExternalColorFormat { get; set; } = "RGB";

    public int PrimaryLastColorDepth { get; set; } = 0;
    public int ExternalLastColorDepth { get; set; } = 0;

    public string PrimaryDynamicRange { get; set; } = "Full";
    public string ExternalDynamicRange { get; set; } = "Full";

    public bool? PrimaryHdr { get; set; }
    public bool? ExternalHdr { get; set; }

    public double PrimaryBlankingFactor { get; set; } = 0;
    public double ExternalBlankingFactor { get; set; } = 0;

    // Default shortcuts (defined out-of-the-box)
    public Key SetMaxRefreshShortcutKey { get; set; } = Key.F12;
    public ModifierKeys SetMaxRefreshShortcutModifiers { get; set; } = ModifierKeys.Control | ModifierKeys.Alt;

    public Key ToggleDisplayShortcutKey { get; set; } = Key.F11;
    public ModifierKeys ToggleDisplayShortcutModifiers { get; set; } = ModifierKeys.Control | ModifierKeys.Alt;

    public SettingsService()
    {
        _configPath = GetConfigPath();
    }

    public int GetPreferredHz(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalMaxHz : PrimaryMaxHz;

    public List<int> GetAvailableHz(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? new List<int>(ExternalAvailableHz) : new List<int>(PrimaryAvailableHz);

    public string GetDisplayName(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalDisplayName : PrimaryDisplayName;

    public int GetPreferredColorDepth(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalColorDepth : PrimaryColorDepth;

    public List<int> GetAvailableColorDepths(DisplayMode mode) =>
        mode == DisplayMode.Secondary
            ? new List<int>(ExternalAvailableColorDepths)
            : new List<int>(PrimaryAvailableColorDepths);

    public (int Width, int Height) GetResolution(DisplayMode mode) =>
        ParseResolution(mode == DisplayMode.Secondary ? ExternalResolution : PrimaryResolution);

    public bool UpdateResolution(DisplayMode mode, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return false;

        string formatted = $"{width}x{height}";
        string existing = mode == DisplayMode.Secondary ? ExternalResolution : PrimaryResolution;
        if (string.Equals(existing, formatted, StringComparison.OrdinalIgnoreCase))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalResolution = formatted;
        else
            PrimaryResolution = formatted;

        Save();
        return true;
    }

    public DisplayConnectorType GetConnector(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalConnector : PrimaryConnector;

    public bool UpdateConnector(DisplayMode mode, DisplayConnectorType connector)
    {
        if (connector == DisplayConnectorType.Unknown)
            return false;

        var existing = mode == DisplayMode.Secondary ? ExternalConnector : PrimaryConnector;
        if (existing == connector)
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalConnector = connector;
        else
            PrimaryConnector = connector;

        Save();
        return true;
    }

    public string GetColorFormat(DisplayMode mode) =>
        BandwidthCalculator.NormalizeColorFormat(mode == DisplayMode.Secondary ? ExternalColorFormat : PrimaryColorFormat);

    public bool UpdateColorFormat(DisplayMode mode, string? format)
    {
        string normalized = BandwidthCalculator.NormalizeColorFormat(format);
        string existing = mode == DisplayMode.Secondary ? ExternalColorFormat : PrimaryColorFormat;
        if (string.Equals(existing, normalized, StringComparison.Ordinal))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalColorFormat = normalized;
        else
            PrimaryColorFormat = normalized;

        Save();
        return true;
    }

    public int GetLastColorDepth(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalLastColorDepth : PrimaryLastColorDepth;

    public bool UpdateLastColorDepth(DisplayMode mode, int bitsPerChannel)
    {
        if (bitsPerChannel < 6)
            return false;

        int existing = mode == DisplayMode.Secondary ? ExternalLastColorDepth : PrimaryLastColorDepth;
        if (existing == bitsPerChannel)
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalLastColorDepth = bitsPerChannel;
        else
            PrimaryLastColorDepth = bitsPerChannel;

        Save();
        return true;
    }

    public string GetDynamicRange(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalDynamicRange : PrimaryDynamicRange;

    public bool UpdateDynamicRange(DisplayMode mode, string? dynamicRange)
    {
        string normalized = string.Equals(dynamicRange, "Limited", StringComparison.OrdinalIgnoreCase)
            ? "Limited"
            : "Full";

        string existing = mode == DisplayMode.Secondary ? ExternalDynamicRange : PrimaryDynamicRange;
        if (string.Equals(existing, normalized, StringComparison.Ordinal))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalDynamicRange = normalized;
        else
            PrimaryDynamicRange = normalized;

        Save();
        return true;
    }

    public bool? GetHdrEnabled(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalHdr : PrimaryHdr;

    public bool UpdateHdrEnabled(DisplayMode mode, bool hdrEnabled)
    {
        bool? existing = mode == DisplayMode.Secondary ? ExternalHdr : PrimaryHdr;
        if (existing == hdrEnabled)
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalHdr = hdrEnabled;
        else
            PrimaryHdr = hdrEnabled;

        Save();
        return true;
    }

    public double GetBlankingFactor(DisplayMode mode) =>
        mode == DisplayMode.Secondary ? ExternalBlankingFactor : PrimaryBlankingFactor;

    public bool UpdateBlankingFactor(DisplayMode mode, double blankingFactor)
    {
        if (blankingFactor < 1.0 || blankingFactor > 1.65)
            return false;

        double rounded = Math.Round(blankingFactor, 4);
        double existing = mode == DisplayMode.Secondary ? ExternalBlankingFactor : PrimaryBlankingFactor;
        if (Math.Abs(existing - rounded) < 0.0005)
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalBlankingFactor = rounded;
        else
            PrimaryBlankingFactor = rounded;

        Save();
        return true;
    }

    public bool UpdateAvailableColorDepths(DisplayMode mode, IEnumerable<int> depths)
    {
        var normalized = depths
            .Where(IsValidColorDepth)
            .Distinct()
            .OrderByDescending(bpc => bpc)
            .ToList();

        if (normalized.Count == 0)
            return false;

        List<int> existing = mode == DisplayMode.Secondary
            ? ExternalAvailableColorDepths
            : PrimaryAvailableColorDepths;

        bool changed = !existing.SequenceEqual(normalized);
        if (changed)
        {
            if (mode == DisplayMode.Secondary)
                ExternalAvailableColorDepths = normalized;
            else
                PrimaryAvailableColorDepths = normalized;
        }

        // If a saved preferred color depth is no longer supported by this display, reset it to Auto (0)
        int saved = GetPreferredColorDepth(mode);
        if (saved > 0 && !normalized.Contains(saved))
        {
            if (mode == DisplayMode.Secondary)
                ExternalColorDepth = 0;
            else
                PrimaryColorDepth = 0;
            changed = true;
        }

        if (changed)
            Save();

        return changed;
    }

    public bool UpdateDisplayName(DisplayMode mode, string? displayName)
    {
        string normalized = displayName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalized))
            return false;

        string existing = mode == DisplayMode.Secondary ? ExternalDisplayName : PrimaryDisplayName;
        if (string.Equals(existing, normalized, StringComparison.Ordinal))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalDisplayName = normalized;
        else
            PrimaryDisplayName = normalized;

        Save();
        return true;
    }

    /// <summary>
    /// Updates the cached refresh rates for the given display mode and saves if changed.
    /// </summary>
    public bool UpdateAvailableHz(DisplayMode mode, IEnumerable<int> rates)
    {
        var normalized = rates
            .Where(hz => hz > 1)
            .Distinct()
            .OrderByDescending(hz => hz)
            .ToList();

        if (normalized.Count == 0)
            return false;

        List<int> existing = mode == DisplayMode.Secondary ? ExternalAvailableHz : PrimaryAvailableHz;
        if (existing.SequenceEqual(normalized))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalAvailableHz = normalized;
        else
            PrimaryAvailableHz = normalized;

        Save();
        return true;
    }

    /// <summary>
    /// Reads an INI string safely using the exact character length returned by GetPrivateProfileStringW.
    /// </summary>
    private string ReadIni(string section, string key, string defaultValue = "")
    {
        char[] buffer = new char[512];
        uint len = NativeMethods.GetPrivateProfileStringW(section, key, defaultValue, buffer, (uint)buffer.Length, _configPath);
        return len > 0 ? new string(buffer, 0, (int)len) : string.Empty;
    }

    /// <summary>
    /// Loads settings from the INI file.
    /// </summary>
    public void Load()
    {
        lock (_lock)
        {
            if (_loaded) return;

            PrimaryDevice = ReadIni("Audio", "Primary");
            SecondaryDevice = ReadIni("Audio", "Secondary");

            if (int.TryParse(ReadIni("Display", "PrimaryMaxHz", "0"), out int primaryMaxHz) && primaryMaxHz >= 0)
                PrimaryMaxHz = primaryMaxHz;

            if (int.TryParse(ReadIni("Display", "ExternalMaxHz", "119"), out int externalMaxHz) && externalMaxHz >= 0)
                ExternalMaxHz = externalMaxHz;

            PrimaryAvailableHz = ParseHzList(ReadIni("Display", "PrimaryAvailableHz"));
            ExternalAvailableHz = ParseHzList(ReadIni("Display", "ExternalAvailableHz"));

            PrimaryDisplayName = ReadIni("Display", "PrimaryName");
            ExternalDisplayName = ReadIni("Display", "ExternalName");

            if (int.TryParse(ReadIni("Display", "PrimaryColorDepth", "0"), out int primaryColorDepth) &&
                (primaryColorDepth == 0 || IsValidColorDepth(primaryColorDepth)))
            {
                PrimaryColorDepth = primaryColorDepth;
            }

            if (int.TryParse(ReadIni("Display", "ExternalColorDepth", "0"), out int externalColorDepth) &&
                (externalColorDepth == 0 || IsValidColorDepth(externalColorDepth)))
            {
                ExternalColorDepth = externalColorDepth;
            }

            PrimaryAvailableColorDepths = ParseColorDepthList(ReadIni("Display", "PrimaryAvailableColorDepths"));
            ExternalAvailableColorDepths = ParseColorDepthList(ReadIni("Display", "ExternalAvailableColorDepths"));

            PrimaryResolution = ReadIni("Display", "PrimaryResolution");
            ExternalResolution = ReadIni("Display", "ExternalResolution");

            if (Enum.TryParse<DisplayConnectorType>(ReadIni("Display", "PrimaryConnector"), true, out var primaryConn))
                PrimaryConnector = primaryConn;

            if (Enum.TryParse<DisplayConnectorType>(ReadIni("Display", "ExternalConnector"), true, out var externalConn))
                ExternalConnector = externalConn;

            PrimaryColorFormat = BandwidthCalculator.NormalizeColorFormat(ReadIni("Display", "PrimaryColorFormat", "RGB"));
            ExternalColorFormat = BandwidthCalculator.NormalizeColorFormat(ReadIni("Display", "ExternalColorFormat", "RGB"));

            if (int.TryParse(ReadIni("Display", "PrimaryLastColorDepth", "0"), out int primaryLastBpc) &&
                (primaryLastBpc == 0 || IsValidColorDepth(primaryLastBpc)))
            {
                PrimaryLastColorDepth = primaryLastBpc;
            }

            if (int.TryParse(ReadIni("Display", "ExternalLastColorDepth", "0"), out int externalLastBpc) &&
                (externalLastBpc == 0 || IsValidColorDepth(externalLastBpc)))
            {
                ExternalLastColorDepth = externalLastBpc;
            }

            PrimaryDynamicRange = string.Equals(ReadIni("Display", "PrimaryDynamicRange", "Full"), "Limited", StringComparison.OrdinalIgnoreCase) ? "Limited" : "Full";
            ExternalDynamicRange = string.Equals(ReadIni("Display", "ExternalDynamicRange", "Full"), "Limited", StringComparison.OrdinalIgnoreCase) ? "Limited" : "Full";

            if (bool.TryParse(ReadIni("Display", "PrimaryHdr"), out bool primaryHdr))
                PrimaryHdr = primaryHdr;

            if (bool.TryParse(ReadIni("Display", "ExternalHdr"), out bool externalHdr))
                ExternalHdr = externalHdr;

            if (double.TryParse(ReadIni("Display", "PrimaryBlankingFactor", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pBlank) && pBlank >= 1.0 && pBlank <= 1.65)
                PrimaryBlankingFactor = pBlank;

            if (double.TryParse(ReadIni("Display", "ExternalBlankingFactor", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double eBlank) && eBlank >= 1.0 && eBlank <= 1.65)
                ExternalBlankingFactor = eBlank;

            // Load Shortcuts
            LoadShortcut("SetMaxRefresh", k => SetMaxRefreshShortcutKey = k, m => SetMaxRefreshShortcutModifiers = m);
            LoadShortcut("ToggleDisplay", k => ToggleDisplayShortcutKey = k, m => ToggleDisplayShortcutModifiers = m);

            _loaded = true;
        }
    }

    private void LoadShortcut(string prefix, Action<Key> setKey, Action<ModifierKeys> setModifiers)
    {
        string keyStr = ReadIni("Shortcuts", $"{prefix}Key");
        if (!string.IsNullOrEmpty(keyStr) && Enum.TryParse<Key>(keyStr, out var key))
        {
            setKey(key);
        }

        string modStr = ReadIni("Shortcuts", $"{prefix}Modifiers");
        if (!string.IsNullOrEmpty(modStr) && Enum.TryParse<ModifierKeys>(modStr, out var modifiers))
        {
            setModifiers(modifiers);
        }
    }

    /// <summary>
    /// Saves settings to the INI file.
    /// </summary>
    public void Save()
    {
        lock (_lock)
        {
            NativeMethods.WritePrivateProfileStringW("Audio", "Primary", PrimaryDevice, _configPath);
            NativeMethods.WritePrivateProfileStringW("Audio", "Secondary", SecondaryDevice, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryMaxHz", PrimaryMaxHz.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalMaxHz", ExternalMaxHz.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryAvailableHz", string.Join(",", PrimaryAvailableHz), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalAvailableHz", string.Join(",", ExternalAvailableHz), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryName", PrimaryDisplayName, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalName", ExternalDisplayName, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryColorDepth", PrimaryColorDepth.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalColorDepth", ExternalColorDepth.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryAvailableColorDepths", string.Join(",", PrimaryAvailableColorDepths), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalAvailableColorDepths", string.Join(",", ExternalAvailableColorDepths), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryResolution", PrimaryResolution, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalResolution", ExternalResolution, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryConnector", PrimaryConnector.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalConnector", ExternalConnector.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryColorFormat", PrimaryColorFormat, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalColorFormat", ExternalColorFormat, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryLastColorDepth", PrimaryLastColorDepth.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalLastColorDepth", ExternalLastColorDepth.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryDynamicRange", PrimaryDynamicRange, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalDynamicRange", ExternalDynamicRange, _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryHdr", PrimaryHdr?.ToString() ?? "", _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalHdr", ExternalHdr?.ToString() ?? "", _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "PrimaryBlankingFactor", PrimaryBlankingFactor.ToString("F4", CultureInfo.InvariantCulture), _configPath);
            NativeMethods.WritePrivateProfileStringW("Display", "ExternalBlankingFactor", ExternalBlankingFactor.ToString("F4", CultureInfo.InvariantCulture), _configPath);

            // Save Shortcuts
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "SetMaxRefreshKey", SetMaxRefreshShortcutKey.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "SetMaxRefreshModifiers", SetMaxRefreshShortcutModifiers.ToString(), _configPath);

            NativeMethods.WritePrivateProfileStringW("Shortcuts", "ToggleDisplayKey", ToggleDisplayShortcutKey.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "ToggleDisplayModifiers", ToggleDisplayShortcutModifiers.ToString(), _configPath);
        }
    }

    private static (int Width, int Height) ParseResolution(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return (0, 0);

        var parts = value.Split(['x', 'X', '×'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out int w) &&
            int.TryParse(parts[1], out int h) &&
            w > 0 && h > 0)
        {
            return (w, h);
        }

        return (0, 0);
    }

    private static bool IsValidColorDepth(int bpc) => bpc is 8 or 10 or 12;

    private static List<int> ParseColorDepthList(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return new List<int>();

        return csv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out int bpc) ? bpc : 0)
            .Where(IsValidColorDepth)
            .Distinct()
            .OrderByDescending(bpc => bpc)
            .ToList();
    }

    private static List<int> ParseHzList(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return new List<int>();

        return csv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out int hz) ? hz : 0)
            .Where(hz => hz > 1)
            .Distinct()
            .OrderByDescending(hz => hz)
            .ToList();
    }

    private static string GetConfigPath()
    {
        char[] modulePath = new char[260]; // MAX_PATH
        NativeMethods.GetModuleFileNameW(IntPtr.Zero, modulePath, (uint)modulePath.Length);

        string path = new string(modulePath).TrimEnd('\0');
        string? directory = Path.GetDirectoryName(path);

        return Path.Combine(directory ?? ".", "audio.ini");
    }
}
