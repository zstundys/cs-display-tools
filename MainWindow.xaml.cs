using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DisplayRefreshRate.Services;
using NAudio.CoreAudioApi;
using Wpf.Ui.Controls;

namespace DisplayRefreshRate;

public partial class MainWindow : FluentWindow
{
    private readonly DisplayService _displayService;
    private readonly NvApiColorService _colorService;
    private readonly AudioService _audioService;
    private readonly SettingsService _settingsService;
    private readonly HotkeyService _hotkeyService;
    private bool _isLoadingDevices;
    private bool _isLoadingRefreshRates;
    private bool _isLoadingColorDepths;

    private sealed class RefreshRateOption
    {
        public int Hz { get; }
        public string DisplayText { get; }

        public RefreshRateOption(int hz, string? displayText = null)
        {
            Hz = hz;
            DisplayText = displayText ?? (hz == 0 ? "Auto (Max)" : $"{hz} Hz");
        }

        public override string ToString() => DisplayText;
    }

    private sealed class ColorDepthOption
    {
        public int BitsPerChannel { get; }
        public string DisplayText { get; }

        public ColorDepthOption(int bitsPerChannel, string? displayText = null)
        {
            BitsPerChannel = bitsPerChannel;
            DisplayText = displayText ?? (bitsPerChannel == 0 ? "Auto" : $"{bitsPerChannel}-bit");
        }

        public override string ToString() => DisplayText;
    }

    public MainWindow(DisplayService displayService, NvApiColorService colorService, AudioService audioService, SettingsService settingsService, HotkeyService hotkeyService)
    {
        InitializeComponent();
        _displayService = displayService;
        _colorService = colorService;
        _audioService = audioService;
        _settingsService = settingsService;
        _hotkeyService = hotkeyService;

        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ConfigureColorDepthVisibility();
        UpdateStatus();
        LoadAudioDevices();
        LoadRefreshRates();
        LoadColorDepths();
        LoadSettings();
    }

    private void ConfigureColorDepthVisibility()
    {
        if (!_colorService.IsAvailable)
        {
            HeaderColorDepthCol.Width = new GridLength(0);
            PrimaryColorDepthCol.Width = new GridLength(0);
            ExternalColorDepthCol.Width = new GridLength(0);
            ColorDepthHeaderText.Visibility = Visibility.Collapsed;
            PrimaryColorDepthCombo.Visibility = Visibility.Collapsed;
            ExternalColorDepthCombo.Visibility = Visibility.Collapsed;
            PrimaryRefreshRateCombo.Margin = new Thickness(0);
            ExternalRefreshRateCombo.Margin = new Thickness(0);
        }
    }

    public void RefreshDisplayInfo()
    {
        UpdateStatus();
        if (!PrimaryRefreshRateCombo.IsDropDownOpen && !ExternalRefreshRateCombo.IsDropDownOpen)
        {
            LoadRefreshRates();
        }
        if (!PrimaryColorDepthCombo.IsDropDownOpen && !ExternalColorDepthCombo.IsDropDownOpen)
        {
            LoadColorDepths();
        }
    }

    private void LoadSettings()
    {
        // Load startup toggle state
        StartupToggle.IsChecked = TrayService.IsRunOnStartupEnabled();
        
        // Load shortcuts
        UpdateShortcutButtons();
    }
    
    private void UpdateShortcutButtons()
    {
        SetMaxRefreshShortcutButton.Content = GetShortcutString(_settingsService.SetMaxRefreshShortcutModifiers, _settingsService.SetMaxRefreshShortcutKey);
        ToggleDisplayShortcutButton.Content = GetShortcutString(_settingsService.ToggleDisplayShortcutModifiers, _settingsService.ToggleDisplayShortcutKey);
    }

    public void UpdateStatus()
    {
        // Update display mode
        var mode = _displayService.GetCurrentMode();
        CurrentModeText.Text = mode == DisplayMode.Primary ? "Primary" : "External";
        CurrentModeBadge.Appearance = mode == DisplayMode.Primary 
            ? ControlAppearance.Success 
            : ControlAppearance.Caution;

        // Update refresh rate
        int hz = _displayService.GetCurrentRefreshRate();
        CurrentHzText.Text = $"{hz} Hz";

        // Update current color depth (NVIDIA)
        if (_colorService.IsAvailable)
        {
            int bpc = _colorService.GetCurrentColorDepth();
            if (bpc > 0)
            {
                CurrentColorDepthText.Text = $"{bpc}-bit";
                CurrentColorDepthRow.Visibility = Visibility.Visible;
            }
            else
            {
                CurrentColorDepthRow.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            CurrentColorDepthRow.Visibility = Visibility.Collapsed;
        }

        // Update monitor friendly names
        UpdateDisplayNames(mode);
    }

    private void UpdateDisplayNames(DisplayMode currentMode)
    {
        var otherMode = currentMode == DisplayMode.Primary ? DisplayMode.Secondary : DisplayMode.Primary;
        var (activeName, otherName) = _displayService.GetDisplayNames();

        _settingsService.UpdateDisplayName(currentMode, activeName);
        _settingsService.UpdateDisplayName(otherMode, otherName);

        string primaryName = _settingsService.GetDisplayName(DisplayMode.Primary);
        string externalName = _settingsService.GetDisplayName(DisplayMode.Secondary);
        string currentName = currentMode == DisplayMode.Primary ? primaryName : externalName;

        SetDisplayNameLabel(PrimaryDisplayNameText, primaryName);
        SetDisplayNameLabel(ExternalDisplayNameText, externalName);
        SetDisplayNameLabel(CurrentDisplayNameText, currentName);
    }

    private static void SetDisplayNameLabel(Wpf.Ui.Controls.TextBlock label, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            label.Text = string.Empty;
            label.ToolTip = null;
            label.Visibility = Visibility.Collapsed;
        }
        else
        {
            label.Text = name;
            label.ToolTip = name;
            label.Visibility = Visibility.Visible;
        }
    }

    private void LoadAudioDevices()
    {
        _isLoadingDevices = true;
        
        try
        {
            PrimaryAudioCombo.Items.Clear();
            SecondaryAudioCombo.Items.Clear();

            // Get currently active devices
            var activeDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            foreach (var device in devices)
            {
                PrimaryAudioCombo.Items.Add(device.FriendlyName);
                SecondaryAudioCombo.Items.Add(device.FriendlyName);
                activeDevices.Add(device.FriendlyName);
            }

            // Add saved devices from config if not already in list (they may be offline)
            if (!string.IsNullOrEmpty(_settingsService.PrimaryDevice) && 
                !activeDevices.Contains(_settingsService.PrimaryDevice))
            {
                PrimaryAudioCombo.Items.Add($"{_settingsService.PrimaryDevice} (offline)");
            }
            
            if (!string.IsNullOrEmpty(_settingsService.SecondaryDevice) && 
                !activeDevices.Contains(_settingsService.SecondaryDevice))
            {
                SecondaryAudioCombo.Items.Add($"{_settingsService.SecondaryDevice} (offline)");
            }

            // Select current settings
            SelectDeviceInCombo(PrimaryAudioCombo, _settingsService.PrimaryDevice);
            SelectDeviceInCombo(SecondaryAudioCombo, _settingsService.SecondaryDevice);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load audio devices: {ex.Message}");
        }
        finally
        {
            _isLoadingDevices = false;
        }
    }

    private static void SelectDeviceInCombo(System.Windows.Controls.ComboBox combo, string deviceName)
    {
        if (string.IsNullOrEmpty(deviceName)) return;

        for (int i = 0; i < combo.Items.Count; i++)
        {
            string? item = combo.Items[i]?.ToString();
            if (item == null) continue;
            
            // Match exact, contains, or offline version
            if (item.Equals(deviceName, StringComparison.OrdinalIgnoreCase) ||
                item.Contains(deviceName, StringComparison.OrdinalIgnoreCase) ||
                deviceName.Contains(item.Replace(" (offline)", ""), StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                break;
            }
        }
    }

    private void PrimaryAudioCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingDevices || PrimaryAudioCombo.SelectedItem == null) return;
        
        // Strip "(offline)" suffix if present
        string device = PrimaryAudioCombo.SelectedItem.ToString() ?? "";
        device = device.Replace(" (offline)", "");
        _settingsService.PrimaryDevice = device;
        _settingsService.Save();
    }

    private void SecondaryAudioCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingDevices || SecondaryAudioCombo.SelectedItem == null) return;
        
        // Strip "(offline)" suffix if present
        string device = SecondaryAudioCombo.SelectedItem.ToString() ?? "";
        device = device.Replace(" (offline)", "");
        _settingsService.SecondaryDevice = device;
        _settingsService.Save();
    }

    private void LoadRefreshRates()
    {
        _isLoadingRefreshRates = true;

        try
        {
            var currentMode = _displayService.GetCurrentMode();
            var liveRates = _displayService.GetAvailableRefreshRates();

            if (liveRates.Count > 0)
            {
                _settingsService.UpdateAvailableHz(currentMode, liveRates);
            }

            bool primaryActive = currentMode == DisplayMode.Primary;
            var primaryRates = primaryActive
                ? liveRates
                : _settingsService.GetAvailableHz(DisplayMode.Primary);

            bool externalActive = currentMode == DisplayMode.Secondary;
            var externalRates = externalActive
                ? liveRates
                : _settingsService.GetAvailableHz(DisplayMode.Secondary);

            PopulateRefreshRateCombo(
                PrimaryRefreshRateCombo,
                primaryRates,
                _settingsService.PrimaryMaxHz,
                primaryActive,
                "Primary");

            PopulateRefreshRateCombo(
                ExternalRefreshRateCombo,
                externalRates,
                _settingsService.ExternalMaxHz,
                externalActive,
                "External");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load refresh rates: {ex.Message}");
        }
        finally
        {
            _isLoadingRefreshRates = false;
        }
    }

    private static void PopulateRefreshRateCombo(
        System.Windows.Controls.ComboBox combo,
        List<int> availableRates,
        int savedHz,
        bool isActive,
        string profileLabel)
    {
        combo.Items.Clear();

        var options = new List<RefreshRateOption>
        {
            new RefreshRateOption(0, "Auto (Max)")
        };

        bool savedMissingFromDetected = savedHz > 0 && !availableRates.Contains(savedHz);
        var mergedRates = availableRates
            .Where(hz => hz > 1)
            .Distinct()
            .ToList();

        if (savedMissingFromDetected)
        {
            mergedRates.Add(savedHz);
        }

        foreach (int hz in mergedRates.OrderByDescending(r => r))
        {
            string label = (savedMissingFromDetected && hz == savedHz && availableRates.Count > 0)
                ? $"{hz} Hz (saved)"
                : $"{hz} Hz";
            options.Add(new RefreshRateOption(hz, label));
        }

        foreach (var option in options)
        {
            combo.Items.Add(option);
        }

        var selected = options.FirstOrDefault(o => o.Hz == savedHz) ?? options[0];
        combo.SelectedItem = selected;

        combo.ToolTip = (availableRates.Count == 0 && !isActive)
            ? $"Switch to {profileLabel} display once to detect supported refresh rates"
            : "Preferred refresh rate for this display (Auto = highest available)";
    }

    private void SetMaxHz_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        app.ApplyPreferredRefreshRate();
    }

    private void ToggleDisplay_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        app.ToggleDisplay();
    }

    private void StartupToggle_Toggled(object sender, RoutedEventArgs e)
    {
        TrayService.SetRunOnStartup(StartupToggle.IsChecked == true);
    }

    private void PrimaryRefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingRefreshRates || PrimaryRefreshRateCombo.SelectedItem is not RefreshRateOption option)
            return;

        _settingsService.PrimaryMaxHz = option.Hz;
        _settingsService.Save();
    }

    private void ExternalRefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingRefreshRates || ExternalRefreshRateCombo.SelectedItem is not RefreshRateOption option)
            return;

        _settingsService.ExternalMaxHz = option.Hz;
        _settingsService.Save();
    }

    private void LoadColorDepths()
    {
        if (!_colorService.IsAvailable)
            return;

        _isLoadingColorDepths = true;

        try
        {
            var currentMode = _displayService.GetCurrentMode();
            var liveDepths = _colorService.GetSupportedColorDepths();

            if (liveDepths.Count > 0)
            {
                _settingsService.UpdateAvailableColorDepths(currentMode, liveDepths);
            }

            bool primaryActive = currentMode == DisplayMode.Primary;
            var primaryDepths = primaryActive
                ? liveDepths
                : _settingsService.GetAvailableColorDepths(DisplayMode.Primary);

            bool externalActive = currentMode == DisplayMode.Secondary;
            var externalDepths = externalActive
                ? liveDepths
                : _settingsService.GetAvailableColorDepths(DisplayMode.Secondary);

            PopulateColorDepthCombo(
                PrimaryColorDepthCombo,
                primaryDepths,
                _settingsService.PrimaryColorDepth);

            PopulateColorDepthCombo(
                ExternalColorDepthCombo,
                externalDepths,
                _settingsService.ExternalColorDepth);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load color depths: {ex.Message}");
        }
        finally
        {
            _isLoadingColorDepths = false;
        }
    }

    private static void PopulateColorDepthCombo(
        System.Windows.Controls.ComboBox combo,
        List<int> availableDepths,
        int savedBpc)
    {
        combo.Items.Clear();

        var options = new List<ColorDepthOption>
        {
            new ColorDepthOption(0, "Auto")
        };

        // Fall back to standard PC/HDMI bit depths if the display hasn't been queried yet
        var depths = availableDepths.Count > 0
            ? new List<int>(availableDepths)
            : new List<int> { 12, 10, 8 };

        if (savedBpc > 0 && !depths.Contains(savedBpc))
        {
            depths.Add(savedBpc);
        }

        foreach (int bpc in depths.Distinct().OrderByDescending(b => b))
        {
            options.Add(new ColorDepthOption(bpc));
        }

        foreach (var option in options)
        {
            combo.Items.Add(option);
        }

        combo.SelectedItem = options.FirstOrDefault(o => o.BitsPerChannel == savedBpc) ?? options[0];
        combo.ToolTip = "Output color depth via NVIDIA driver (Auto = don't override)";
    }

    private void PrimaryColorDepthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingColorDepths || PrimaryColorDepthCombo.SelectedItem is not ColorDepthOption option)
            return;

        _settingsService.PrimaryColorDepth = option.BitsPerChannel;
        _settingsService.Save();
    }

    private void ExternalColorDepthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingColorDepths || ExternalColorDepthCombo.SelectedItem is not ColorDepthOption option)
            return;

        _settingsService.ExternalColorDepth = option.BitsPerChannel;
        _settingsService.Save();
    }

    private void SetMaxRefreshShortcut_Click(object sender, RoutedEventArgs e)
    {
        EditShortcut("Set Preferred Refresh Rate", 
            _settingsService.SetMaxRefreshShortcutKey, 
            _settingsService.SetMaxRefreshShortcutModifiers,
            (key, modifiers) => 
            {
                _settingsService.SetMaxRefreshShortcutKey = key;
                _settingsService.SetMaxRefreshShortcutModifiers = modifiers;
                _settingsService.Save();
                UpdateShortcutButtons();
            });
    }

    private void ToggleDisplayShortcut_Click(object sender, RoutedEventArgs e)
    {
        EditShortcut("Toggle Display + Audio", 
            _settingsService.ToggleDisplayShortcutKey, 
            _settingsService.ToggleDisplayShortcutModifiers,
            (key, modifiers) => 
            {
                _settingsService.ToggleDisplayShortcutKey = key;
                _settingsService.ToggleDisplayShortcutModifiers = modifiers;
                _settingsService.Save();
                UpdateShortcutButtons();
            });
    }

    private void RestoreSetMaxRefreshShortcut_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.SetMaxRefreshShortcutKey = Key.F12;
        _settingsService.SetMaxRefreshShortcutModifiers = ModifierKeys.Control | ModifierKeys.Alt;
        _settingsService.Save();
        UpdateShortcutButtons();
        
        var app = (App)System.Windows.Application.Current;
        app.RefreshHotkeys();
    }

    private void RestoreToggleDisplayShortcut_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.ToggleDisplayShortcutKey = Key.F11;
        _settingsService.ToggleDisplayShortcutModifiers = ModifierKeys.Control | ModifierKeys.Alt;
        _settingsService.Save();
        UpdateShortcutButtons();
        
        var app = (App)System.Windows.Application.Current;
        app.RefreshHotkeys();
    }

    private void EditShortcut(string title, Key currentKey, ModifierKeys currentModifiers, Action<Key, ModifierKeys> onSave)
    {
        var app = (App)System.Windows.Application.Current;
        app.UnregisterHotkeys();
        
        try
        {
            var editor = new ShortcutEditorWindow(currentKey, currentModifiers)
            {
                Owner = this,
                Title = $"Edit Shortcut: {title}"
            };
            
            if (editor.ShowDialog() == true)
            {
                onSave(editor.ResultKey, editor.ResultModifiers);
            }
        }
        finally
        {
            app.RefreshHotkeys();
        }
    }
    
    private string GetShortcutString(ModifierKeys modifiers, Key key)
    {
        var sb = new System.Text.StringBuilder();
        if ((modifiers & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
        if ((modifiers & ModifierKeys.Alt) != 0) sb.Append("Alt+");
        if ((modifiers & ModifierKeys.Shift) != 0) sb.Append("Shift+");
        if ((modifiers & ModifierKeys.Windows) != 0) sb.Append("Win+");
        sb.Append(GetFriendlyKeyName(key));
        return sb.ToString();
    }

    private static string GetFriendlyKeyName(Key key)
    {
        return key switch
        {
            Key.Next => "PageDown",
            Key.Prior => "PageUp",
            Key.Back => "Backspace",
            Key.Capital => "CapsLock",
            Key.Escape => "Esc",
            Key.Return => "Enter",
            Key.Snapshot => "PrintScreen",
            Key.Scroll => "ScrollLock",
            _ => key.ToString()
        };
    }

    // Window now closes normally to free GPU memory
    // App.xaml.cs will recreate it when needed
}
