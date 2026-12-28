using System.Windows;
using System.Windows.Input;
using DisplayRefreshRate.Services;
using Wpf.Ui.Appearance;

namespace DisplayRefreshRate;

public partial class App : System.Windows.Application
{
    private TrayService? _trayService;
    private HotkeyService? _hotkeyService;
    private GamepadService? _gamepadService;
    private DisplayService? _displayService;
    private NvApiColorService? _colorService;
    private AudioService? _audioService;
    private SettingsService? _settingsService;
    private MainWindow? _mainWindow;  // Created on-demand, destroyed when closed
    private int _lastKnownHz;
    private int _toggleSequence;
    private volatile bool _isTogglingDisplay;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        
        // Apply system theme (light/dark) on startup
        var systemTheme = ApplicationThemeManager.GetSystemTheme();
        var appTheme = systemTheme == SystemTheme.Dark || systemTheme == SystemTheme.HC1 || systemTheme == SystemTheme.HC2 
            ? ApplicationTheme.Dark 
            : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(appTheme);

        try
        {
            // Initialize services
            _settingsService = new SettingsService();
            _settingsService.Load();

            _displayService = new DisplayService();
            _colorService = new NvApiColorService();
            _audioService = new AudioService(_settingsService);
            
            // Set initial display mode for audio service
            _audioService.SetCurrentDisplayMode(_displayService.GetCurrentMode() == DisplayMode.Secondary);
            _audioService.Initialize();

            _hotkeyService = new HotkeyService();
            
            // Register hotkeys
            RefreshHotkeys();
            
            // Listen for display changes (resolution, Hz changes from Windows or other apps)
            _hotkeyService.OnDisplayChanged = OnDisplayChanged;

            // Xbox / XInput: Back+Start toggles display + audio
            _gamepadService = new GamepadService();
            _gamepadService.OnBackStartPressed = () => Dispatcher.Invoke(ToggleDisplay);

            // Initialize tray (window created on-demand to save GPU memory)
            _trayService = new TrayService();
            _trayService.AddMenuItem("Open Settings", ShowSettings);
            _trayService.AddSeparator();
            _trayService.AddMenuItem(() => $"Set Preferred Refresh Rate ({GetShortcutString(_settingsService.SetMaxRefreshShortcutModifiers, _settingsService.SetMaxRefreshShortcutKey)})", ApplyPreferredRefreshRate);
            _trayService.AddMenuItem(() => $"Toggle Display+Audio ({GetShortcutString(_settingsService.ToggleDisplayShortcutModifiers, _settingsService.ToggleDisplayShortcutKey)})", ToggleDisplay);
            _trayService.AddSeparator();
            _trayService.AddMenuItem("Exit", () => Shutdown());
            
            // Cache detected refresh rates for the current display
            CacheCurrentDisplayRefreshRates();

            // Apply preferred refresh rate & color depth on startup only if not already at target
            var currentMode = _displayService.GetCurrentMode();
            int preferredHz = _settingsService.GetPreferredHz(currentMode);
            int currentHz = _displayService.GetCurrentRefreshRate();
            int targetHz = _displayService.GetTargetRefreshRate(null, preferredHz);
            if (targetHz > 0 && currentHz != targetHz)
            {
                _displayService.SetPreferredRefreshRate(null, preferredHz);
                currentHz = _displayService.GetCurrentRefreshRate();
            }

            int preferredBpc = _settingsService.GetPreferredColorDepth(currentMode);
            if (preferredBpc > 0)
            {
                _colorService.SetColorDepth(preferredBpc);
            }
            
            _lastKnownHz = currentHz;
            _trayService.Initialize(_lastKnownHz);
            _trayService.OnDoubleClick = ShowSettings;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Failed to initialize: {ex.Message}\n\n{ex.StackTrace}", 
                "DisplayRefreshRate Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    public void RefreshHotkeys()
    {
        if (_hotkeyService == null || _settingsService == null) return;

        // Unregister existing first (safe to call even if not registered)
        UnregisterHotkeys();

        // Register new
        _hotkeyService.RegisterHotkey(HotkeyId.SetMaxRefresh, 
            _settingsService.SetMaxRefreshShortcutModifiers, 
            _settingsService.SetMaxRefreshShortcutKey, 
            ApplyPreferredRefreshRate);

        _hotkeyService.RegisterHotkey(HotkeyId.ToggleDisplay, 
            _settingsService.ToggleDisplayShortcutModifiers, 
            _settingsService.ToggleDisplayShortcutKey, 
            ToggleDisplay);
            
        // Update tray menu if it exists (to show new shortcuts in tooltips/items)
        _trayService?.RefreshContextMenu();
    }

    public void UnregisterHotkeys()
    {
        if (_hotkeyService == null) return;
        _hotkeyService.UnregisterHotkey(HotkeyId.SetMaxRefresh);
        _hotkeyService.UnregisterHotkey(HotkeyId.ToggleDisplay);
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

    private void ShowSettings()
    {
        bool created = false;
        // Create window on-demand if it doesn't exist or was closed
        if (_mainWindow == null || !_mainWindow.IsLoaded)
        {
            _mainWindow = new MainWindow(_displayService!, _colorService!, _audioService!, _settingsService!, _hotkeyService!);
            _mainWindow.Closed += (s, e) => _mainWindow = null;  // Clear reference when closed
            
            // Watch for system theme changes on this window
            SystemThemeWatcher.Watch(_mainWindow);
            created = true;
        }
        
        if (!created)
        {
            _mainWindow.RefreshDisplayInfo();
        }
        _mainWindow.Show();
        _mainWindow.Activate();
    }

    public void ApplyPreferredRefreshRate()
    {
        if (_displayService == null || _settingsService == null) return;

        var mode = _displayService.GetCurrentMode();
        int preferredHz = _settingsService.GetPreferredHz(mode);
        _displayService.SetPreferredRefreshRate(null, preferredHz);

        int preferredBpc = _settingsService.GetPreferredColorDepth(mode);
        if (preferredBpc > 0)
        {
            _colorService?.SetColorDepth(preferredBpc);
        }

        UpdateTrayIcon();
        _mainWindow?.UpdateStatus();
    }

    public void CacheCurrentDisplayRefreshRates(DisplayMode? mode = null)
    {
        if (_displayService == null || _settingsService == null) return;

        var targetMode = mode ?? _displayService.GetCurrentMode();
        var otherMode = targetMode == DisplayMode.Primary ? DisplayMode.Secondary : DisplayMode.Primary;

        var rates = _displayService.GetAvailableRefreshRates();
        _settingsService.UpdateAvailableHz(targetMode, rates);

        var (width, height) = _displayService.GetCurrentResolution();
        _settingsService.UpdateResolution(targetMode, width, height);

        var (activeTarget, otherTarget) = _displayService.GetDisplayTargets();
        _settingsService.UpdateDisplayName(targetMode, activeTarget.Name);
        _settingsService.UpdateConnector(targetMode, activeTarget.Connector);
        _settingsService.UpdateDisplayName(otherMode, otherTarget.Name);
        _settingsService.UpdateConnector(otherMode, otherTarget.Connector);

        var telemetry = _displayService.GetActiveSignalTelemetry();
        _settingsService.UpdateHdrEnabled(targetMode, telemetry.HdrEnabled);
        if (telemetry.BlankingFactor >= 1.0)
            _settingsService.UpdateBlankingFactor(targetMode, telemetry.BlankingFactor);

        if (_colorService is { IsAvailable: true })
        {
            var (currentBpc, colorFormat, dynamicRange) = _colorService.GetCurrentColorInfo();
            _settingsService.UpdateLastColorDepth(targetMode, currentBpc > 0 ? currentBpc : telemetry.BitsPerColorChannel);
            _settingsService.UpdateColorFormat(targetMode, colorFormat);
            _settingsService.UpdateDynamicRange(targetMode, dynamicRange);

            var colorDepths = _colorService.GetSupportedColorDepths(null, activeTarget.MaxEdidColorDepthBpc);
            _settingsService.UpdateAvailableColorDepths(targetMode, colorDepths);
        }
        else if (telemetry.BitsPerColorChannel > 0)
        {
            _settingsService.UpdateLastColorDepth(targetMode, telemetry.BitsPerColorChannel);
            _settingsService.UpdateColorFormat(targetMode, telemetry.ColorFormat);
        }

        // Also populate the standby display's supported color depths from its EDID if connected
        if (otherTarget.MaxEdidColorDepthBpc >= 8)
        {
            var otherDepths = DisplayService.BuildColorDepthListFromMax(otherTarget.MaxEdidColorDepthBpc);
            _settingsService.UpdateAvailableColorDepths(otherMode, otherDepths);
        }
    }

    private void UpdateTrayIcon()
    {
        if (_displayService != null && _trayService != null)
        {
            _lastKnownHz = _displayService.GetCurrentRefreshRate();
            _trayService.UpdateRefreshRate(_lastKnownHz);
        }
    }

    private void OnDisplayChanged()
    {
        // Called when Windows notifies us of display setting changes
        // Add a small delay as the display might not be fully initialized yet
        Task.Run(async () =>
        {
            try
            {
                // Wait for display to settle
                await Task.Delay(500);
                
                Dispatcher.Invoke(() =>
                {
                    if (_displayService == null || _trayService == null) return;

                    // Don't cache rates mid-toggle while Windows is still switching displays
                    if (!_isTogglingDisplay)
                    {
                        CacheCurrentDisplayRefreshRates();
                    }

                    int currentHz = _displayService.GetCurrentRefreshRate();
                    if (currentHz > 0)
                    {
                        _lastKnownHz = currentHz;
                        _trayService.UpdateRefreshRate(currentHz);
                    }
                    
                    // Refresh context menu to fix DPI scaling after display switch
                    _trayService.RefreshContextMenu();

                    if (_mainWindow != null && _mainWindow.IsLoaded && !_isTogglingDisplay)
                    {
                        _mainWindow.RefreshDisplayInfo();
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"OnDisplayChanged error: {ex.Message}");
            }
        });
    }

    public void ToggleDisplay()
    {
        if (_displayService == null || _audioService == null || _settingsService == null) return;

        int toggleSeq = Interlocked.Increment(ref _toggleSequence);
        _isTogglingDisplay = true;

        bool switchingToExternal = _displayService.IsPrimaryDisplayOnly();
        var targetMode = switchingToExternal ? DisplayMode.Secondary : DisplayMode.Primary;

        _displayService.TogglePrimarySecondaryDisplay();
        _audioService.SetCurrentDisplayMode(switchingToExternal);

        // Update mode indicator immediately if settings window is open
        _mainWindow?.UpdateStatus();

        // Run audio switch in background to avoid blocking UI thread
        Task.Run(() => _audioService.SetDefaultAudioForMode(switchingToExternal));

        // Cache available rates and apply preferred refresh rate after display switch settles
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(3000);  // Wait for display switch to complete
                if (toggleSeq != _toggleSequence) return;

                CacheCurrentDisplayRefreshRates(targetMode);

                int preferredHz = _settingsService.GetPreferredHz(targetMode);
                _displayService.SetPreferredRefreshRate(null, preferredHz);

                int preferredBpc = _settingsService.GetPreferredColorDepth(targetMode);
                if (preferredBpc > 0)
                {
                    _colorService?.SetColorDepth(preferredBpc);
                }
                
                // Wait a bit more for the Hz change to apply, then update tray and UI
                await Task.Delay(1000);
                if (toggleSeq != _toggleSequence) return;

                Dispatcher.Invoke(() =>
                {
                    int currentHz = _displayService.GetCurrentRefreshRate();
                    if (currentHz > 0)
                    {
                        _lastKnownHz = currentHz;
                        _trayService?.UpdateRefreshRate(currentHz);
                    }

                    if (_mainWindow != null && _mainWindow.IsLoaded)
                    {
                        _mainWindow.RefreshDisplayInfo();
                    }
                });
            }
            finally
            {
                if (toggleSeq == _toggleSequence)
                {
                    _isTogglingDisplay = false;
                }
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _gamepadService?.Dispose();
        _hotkeyService?.Dispose();
        _trayService?.Dispose();
        _colorService?.Dispose();
        _audioService?.Shutdown();
        
        base.OnExit(e);
    }
}

// Enums used across the application
public enum HotkeyId
{
    SetMaxRefresh = 1,
    ToggleDisplay = 2
}

public enum DisplayMode
{
    Primary = 0,
    Secondary = 1
}
