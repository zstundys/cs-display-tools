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

            // Save Shortcuts
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "SetMaxRefreshKey", SetMaxRefreshShortcutKey.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "SetMaxRefreshModifiers", SetMaxRefreshShortcutModifiers.ToString(), _configPath);

            NativeMethods.WritePrivateProfileStringW("Shortcuts", "ToggleDisplayKey", ToggleDisplayShortcutKey.ToString(), _configPath);
            NativeMethods.WritePrivateProfileStringW("Shortcuts", "ToggleDisplayModifiers", ToggleDisplayShortcutModifiers.ToString(), _configPath);
        }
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
