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

    public bool UpdateAvailableColorDepths(DisplayMode mode, IEnumerable<int> depths)
    {
        var normalized = depths
            .Where(bpc => bpc >= 6)
            .Distinct()
            .OrderByDescending(bpc => bpc)
            .ToList();

        if (normalized.Count == 0)
            return false;

        List<int> existing = mode == DisplayMode.Secondary
            ? ExternalAvailableColorDepths
            : PrimaryAvailableColorDepths;

        if (existing.SequenceEqual(normalized))
            return false;

        if (mode == DisplayMode.Secondary)
            ExternalAvailableColorDepths = normalized;
        else
            PrimaryAvailableColorDepths = normalized;

        Save();
        return true;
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
    /// Loads settings from the INI file.
    /// </summary>
    public void Load()
    {
        lock (_lock)
        {
            if (_loaded) return;

            char[] buffer = new char[512];

            NativeMethods.GetPrivateProfileStringW("Audio", "Primary", "", buffer, (uint)buffer.Length, _configPath);
            PrimaryDevice = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Audio", "Secondary", "", buffer, (uint)buffer.Length, _configPath);
            SecondaryDevice = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryMaxHz", "0", buffer, (uint)buffer.Length, _configPath);
            string primaryMaxHzStr = new string(buffer).TrimEnd('\0');
            if (int.TryParse(primaryMaxHzStr, out int primaryMaxHz) && primaryMaxHz >= 0)
            {
                PrimaryMaxHz = primaryMaxHz;
            }

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalMaxHz", "119", buffer, (uint)buffer.Length, _configPath);
            string externalMaxHzStr = new string(buffer).TrimEnd('\0');
            if (int.TryParse(externalMaxHzStr, out int externalMaxHz) && externalMaxHz >= 0)
            {
                ExternalMaxHz = externalMaxHz;
            }

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryAvailableHz", "", buffer, (uint)buffer.Length, _configPath);
            PrimaryAvailableHz = ParseHzList(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalAvailableHz", "", buffer, (uint)buffer.Length, _configPath);
            ExternalAvailableHz = ParseHzList(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryName", "", buffer, (uint)buffer.Length, _configPath);
            PrimaryDisplayName = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalName", "", buffer, (uint)buffer.Length, _configPath);
            ExternalDisplayName = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryColorDepth", "0", buffer, (uint)buffer.Length, _configPath);
            if (int.TryParse(new string(buffer).TrimEnd('\0'), out int primaryColorDepth) && primaryColorDepth >= 0)
            {
                PrimaryColorDepth = primaryColorDepth;
            }

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalColorDepth", "0", buffer, (uint)buffer.Length, _configPath);
            if (int.TryParse(new string(buffer).TrimEnd('\0'), out int externalColorDepth) && externalColorDepth >= 0)
            {
                ExternalColorDepth = externalColorDepth;
            }

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryAvailableColorDepths", "", buffer, (uint)buffer.Length, _configPath);
            PrimaryAvailableColorDepths = ParseHzList(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalAvailableColorDepths", "", buffer, (uint)buffer.Length, _configPath);
            ExternalAvailableColorDepths = ParseHzList(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryResolution", "", buffer, (uint)buffer.Length, _configPath);
            PrimaryResolution = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalResolution", "", buffer, (uint)buffer.Length, _configPath);
            ExternalResolution = new string(buffer).TrimEnd('\0');

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryConnector", "", buffer, (uint)buffer.Length, _configPath);
            if (Enum.TryParse<DisplayConnectorType>(new string(buffer).TrimEnd('\0'), true, out var primaryConn))
                PrimaryConnector = primaryConn;

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalConnector", "", buffer, (uint)buffer.Length, _configPath);
            if (Enum.TryParse<DisplayConnectorType>(new string(buffer).TrimEnd('\0'), true, out var externalConn))
                ExternalConnector = externalConn;

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryColorFormat", "RGB", buffer, (uint)buffer.Length, _configPath);
            PrimaryColorFormat = BandwidthCalculator.NormalizeColorFormat(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalColorFormat", "RGB", buffer, (uint)buffer.Length, _configPath);
            ExternalColorFormat = BandwidthCalculator.NormalizeColorFormat(new string(buffer).TrimEnd('\0'));

            NativeMethods.GetPrivateProfileStringW("Display", "PrimaryLastColorDepth", "0", buffer, (uint)buffer.Length, _configPath);
            if (int.TryParse(new string(buffer).TrimEnd('\0'), out int primaryLastBpc) && primaryLastBpc >= 0)
                PrimaryLastColorDepth = primaryLastBpc;

            NativeMethods.GetPrivateProfileStringW("Display", "ExternalLastColorDepth", "0", buffer, (uint)buffer.Length, _configPath);
            if (int.TryParse(new string(buffer).TrimEnd('\0'), out int externalLastBpc) && externalLastBpc >= 0)
                ExternalLastColorDepth = externalLastBpc;

            // Load Shortcuts
            LoadShortcut("SetMaxRefresh", k => SetMaxRefreshShortcutKey = k, m => SetMaxRefreshShortcutModifiers = m);
            LoadShortcut("ToggleDisplay", k => ToggleDisplayShortcutKey = k, m => ToggleDisplayShortcutModifiers = m);

            _loaded = true;
        }
    }

    private void LoadShortcut(string prefix, Action<Key> setKey, Action<ModifierKeys> setModifiers)
    {
        char[] buffer = new char[256];

        NativeMethods.GetPrivateProfileStringW("Shortcuts", $"{prefix}Key", "", buffer, (uint)buffer.Length, _configPath);
        string keyStr = new string(buffer).TrimEnd('\0');
        if (!string.IsNullOrEmpty(keyStr) && Enum.TryParse<Key>(keyStr, out var key))
        {
            setKey(key);
        }

        NativeMethods.GetPrivateProfileStringW("Shortcuts", $"{prefix}Modifiers", "", buffer, (uint)buffer.Length, _configPath);
        string modStr = new string(buffer).TrimEnd('\0');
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
