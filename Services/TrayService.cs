using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using H.NotifyIcon;
using Microsoft.Win32;

namespace DisplayRefreshRate.Services;

public class TrayService : IDisposable
{
    private TaskbarIcon? _trayIcon;
    private ContextMenu _contextMenu;
    private bool _disposed;
    private Icon? _currentIcon;
    
    // Store menu item definitions for recreation
    // TextFunc allows dynamic text (e.g., for checkmark state)
    private readonly List<(Func<string> TextFunc, Action? OnClick, bool IsSeparator)> _menuItems = new();

    public Action? OnDoubleClick { get; set; }

    public TrayService()
    {
        _contextMenu = new ContextMenu();
    }

    /// <summary>
    /// Adds a menu item to the tray context menu.
    /// </summary>
    public void AddMenuItem(string text, Action onClick)
    {
        AddMenuItem(() => text, onClick);
    }

    /// <summary>
    /// Adds a menu item with dynamic text (evaluated each time menu is shown/refreshed).
    /// </summary>
    public void AddMenuItem(Func<string> textFunc, Action onClick)
    {
        _menuItems.Add((textFunc, onClick, false));
        var menuItem = new MenuItem { Header = textFunc() };
        menuItem.Click += (s, e) => onClick();
        _contextMenu.Items.Add(menuItem);
    }

    /// <summary>
    /// Adds a separator to the tray context menu.
    /// </summary>
    public void AddSeparator()
    {
        _menuItems.Add((() => "", null, true));
        _contextMenu.Items.Add(new Separator());
    }

    #region Startup Management

    private const string StartupRegistryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedRegistryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string AppName = "DisplayRefreshRate";
    private static readonly byte[] StartupApprovedEnabledValue = [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    /// <summary>
    /// Returns true if the app is registered to run on Windows startup,
    /// points to an existing executable, and has not been disabled in Windows Startup Apps.
    /// </summary>
    public static bool IsRunOnStartupEnabled()
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, false);
            if (runKey?.GetValue(AppName) is not string command || string.IsNullOrWhiteSpace(command))
                return false;

            string? registeredPath = ExtractExecutablePath(command);
            if (string.IsNullOrEmpty(registeredPath) || !File.Exists(registeredPath))
                return false;

            // Windows Task Manager / Startup Apps stores disabled overrides in StartupApproved\Run.
            // Byte 0 is even (e.g. 0x02, 0x06) when enabled and odd (e.g. 0x03, 0x07) when disabled.
            using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRegistryKey, false);
            if (approvedKey?.GetValue(AppName) is byte[] state && state.Length > 0 && (state[0] & 1) != 0)
                return false;

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enables or disables running on Windows startup, keeping Windows StartupApproved state in sync.
    /// </summary>
    public static void SetRunOnStartup(bool enable)
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true);
            if (runKey == null) return;

            if (enable)
            {
                string exePath = Environment.ProcessPath ?? "";
                if (!string.IsNullOrEmpty(exePath))
                {
                    runKey.SetValue(AppName, $"\"{exePath}\"");

                    // Clear any Windows Task Manager / Startup Apps disabled override so the app actually launches on boot
                    using var approvedKey = Registry.CurrentUser.CreateSubKey(StartupApprovedRegistryKey, true);
                    approvedKey?.SetValue(AppName, StartupApprovedEnabledValue, RegistryValueKind.Binary);
                }
            }
            else
            {
                runKey.DeleteValue(AppName, false);

                using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRegistryKey, true);
                approvedKey?.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SetRunOnStartup error: {ex.Message}");
        }
    }

    private static string? ExtractExecutablePath(string command)
    {
        string trimmed = command.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        if (trimmed[0] == '"')
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            return closingQuote > 1 ? trimmed.Substring(1, closingQuote - 1) : trimmed.Trim('"');
        }

        if (File.Exists(trimmed))
            return trimmed;

        int firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed.Substring(0, firstSpace) : trimmed;
    }

    #endregion

    /// <summary>
    /// Initializes the tray icon and shows it.
    /// </summary>
    public void Initialize(int currentHz = 0)
    {
        _currentIcon = CreateCustomIcon(currentHz);
        _trayIcon = new TaskbarIcon
        {
            ToolTipText = $"DisplayRefreshRate - {currentHz}Hz\nDouble-click for settings",
            ContextMenu = _contextMenu,
            Icon = _currentIcon,
            Visibility = Visibility.Visible
        };

        _trayIcon.TrayMouseDoubleClick += (s, e) => OnDoubleClick?.Invoke();
        
        // Force the icon to be created immediately
        _trayIcon.ForceCreate();
    }

    /// <summary>
    /// Updates the tray icon to show the current refresh rate.
    /// </summary>
    public void UpdateRefreshRate(int hz)
    {
        if (_trayIcon == null || _disposed) return;

        try
        {
            // Dispose old icon to prevent handle leak
            var oldIcon = _currentIcon;
            _currentIcon = CreateCustomIcon(hz);
            _trayIcon.Icon = _currentIcon;
            _trayIcon.ToolTipText = $"DisplayRefreshRate - {hz}Hz\nDouble-click for settings";
            oldIcon?.Dispose();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"UpdateRefreshRate error: {ex.Message}");
        }
    }

    /// <summary>
    /// Rebuilds the context menu to fix DPI scaling issues after display switch.
    /// </summary>
    public void RefreshContextMenu()
    {
        if (_trayIcon == null || _disposed) return;

        try
        {
            // Create a completely new ContextMenu to force DPI refresh
            var newMenu = new ContextMenu();
            
            foreach (var (textFunc, onClick, isSeparator) in _menuItems)
            {
                if (isSeparator)
                {
                    newMenu.Items.Add(new Separator());
                }
                else if (onClick != null)
                {
                    var menuItem = new MenuItem { Header = textFunc() };  // Evaluate text dynamically
                    var action = onClick; // Capture for closure
                    menuItem.Click += (s, e) => action();
                    newMenu.Items.Add(menuItem);
                }
            }
            
            _trayIcon.ContextMenu = newMenu;
            _contextMenu = newMenu;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"RefreshContextMenu error: {ex.Message}");
        }
    }

    private static Icon CreateCustomIcon(int hz = 0)
    {
        // Create a 256x256 icon at a fixed 96 DPI so text size never scales with monitor DPI
        const int size = 256;
        using var bitmap = new Bitmap(size, size);
        bitmap.SetResolution(96f, 96f);
        using var g = Graphics.FromImage(bitmap);
        
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // Colors - cyan/teal accent
        var accentColor = Color.FromArgb(0, 210, 210);
        var darkColor = Color.FromArgb(30, 30, 40);
        
        using var accentBrush = new SolidBrush(accentColor);
        using var darkBrush = new SolidBrush(darkColor);
        using var accentPen = new Pen(accentColor, 14f);

        // Background circle
        g.FillEllipse(darkBrush, 8, 8, 240, 240);
        g.DrawEllipse(accentPen, 8, 8, 240, 240);

        // Use GraphicsUnit.Pixel so the font size is strictly in bitmap pixels, completely DPI-independent
        string text = hz > 0 ? hz.ToString() : "Hz";
        float fontSize = text.Length >= 3 ? 86f : (text.Length == 2 ? 112f : 124f);

        using var font = new Font("Consolas", fontSize, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        // Center inside the circle (slight vertical nudge for numeric cap-height optical centering)
        var textRect = new RectangleF(0, 6, size, size);
        g.DrawString(text, font, accentBrush, textRect, sf);

        // Convert to icon
        IntPtr hIcon = bitmap.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    private static GraphicsPath CreateRoundedRectangle(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _trayIcon?.Dispose();
        _trayIcon = null;
        _currentIcon?.Dispose();
        _currentIcon = null;
    }
}

