using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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

    private BandwidthEstimate? _primaryEstimate;
    private BandwidthEstimate? _externalEstimate;
    private int _liveRefreshRate;
    private int _liveColorDepth;
    private string _liveColorFormat = "RGB";
    private (int Width, int Height) _liveResolution;

    private static readonly SolidColorBrush BrushGreen = CreateFrozenBrush(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush BrushAmber = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush BrushOrange = CreateFrozenBrush(0xF9, 0x73, 0x16);
    private static readonly SolidColorBrush BrushRed = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush BrushIndigo = CreateFrozenBrush(0x63, 0x66, 0xF1);

    private static readonly SolidColorBrush BadgeBgGreen = CreateFrozenBrush(0x22, 0xC5, 0x5E, 0x26);
    private static readonly SolidColorBrush BadgeBgAmber = CreateFrozenBrush(0xF5, 0x9E, 0x0B, 0x26);
    private static readonly SolidColorBrush BadgeBgOrange = CreateFrozenBrush(0xF9, 0x73, 0x16, 0x26);
    private static readonly SolidColorBrush BadgeBgRed = CreateFrozenBrush(0xEF, 0x44, 0x44, 0x26);
    private static readonly SolidColorBrush BadgeBgIndigo = CreateFrozenBrush(0x63, 0x66, 0xF1, 0x26);

    private static readonly SolidColorBrush TickLineBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF, 0x88);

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

    public MainWindow(
        DisplayService displayService,
        NvApiColorService colorService,
        AudioService audioService,
        SettingsService settingsService,
        HotkeyService hotkeyService)
    {
        InitializeComponent();
        _displayService = displayService;
        _colorService = colorService;
        _audioService = audioService;
        _settingsService = settingsService;
        _hotkeyService = hotkeyService;

        Loaded += MainWindow_Loaded;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ConfigureColorDepthVisibility();
        LoadAudioDevices();
        LoadRefreshRates();
        LoadColorDepths();
        UpdateStatus();
        LoadSettings();
    }

    private void ConfigureColorDepthVisibility()
    {
        if (!_colorService.IsAvailable)
        {
            PrimaryColorGapCol.Width = new GridLength(0);
            PrimaryColorDepthCol.Width = new GridLength(0);
            PrimaryColorDepthPanel.Visibility = Visibility.Collapsed;

            ExternalColorGapCol.Width = new GridLength(0);
            ExternalColorDepthCol.Width = new GridLength(0);
            ExternalColorDepthPanel.Visibility = Visibility.Collapsed;
        }
    }

    public void RefreshDisplayInfo()
    {
        if (!PrimaryRefreshRateCombo.IsDropDownOpen && !ExternalRefreshRateCombo.IsDropDownOpen)
        {
            LoadRefreshRates();
        }
        if (!PrimaryColorDepthCombo.IsDropDownOpen && !ExternalColorDepthCombo.IsDropDownOpen)
        {
            LoadColorDepths();
        }
        UpdateStatus();
    }

    private void LoadSettings()
    {
        StartupToggle.IsChecked = TrayService.IsRunOnStartupEnabled();
        UpdateShortcutButtons();
    }

    private void UpdateShortcutButtons()
    {
        SetMaxRefreshShortcutButton.Content = GetShortcutString(_settingsService.SetMaxRefreshShortcutModifiers, _settingsService.SetMaxRefreshShortcutKey);
        ToggleDisplayShortcutButton.Content = GetShortcutString(_settingsService.ToggleDisplayShortcutModifiers, _settingsService.ToggleDisplayShortcutKey);
    }

    public void UpdateStatus()
    {
        var currentMode = _displayService.GetCurrentMode();
        var otherMode = currentMode == DisplayMode.Primary ? DisplayMode.Secondary : DisplayMode.Primary;

        // Read live display state
        _liveRefreshRate = _displayService.GetCurrentRefreshRate();
        _liveResolution = _displayService.GetCurrentResolution();
        _settingsService.UpdateResolution(currentMode, _liveResolution.Width, _liveResolution.Height);

        var (activeTarget, otherTarget) = _displayService.GetDisplayTargets();
        _settingsService.UpdateDisplayName(currentMode, activeTarget.Name);
        _settingsService.UpdateConnector(currentMode, activeTarget.Connector);
        _settingsService.UpdateDisplayName(otherMode, otherTarget.Name);
        _settingsService.UpdateConnector(otherMode, otherTarget.Connector);

        if (_colorService.IsAvailable)
        {
            var (bpc, format) = _colorService.GetCurrentColorInfo();
            _liveColorDepth = bpc;
            _liveColorFormat = format;
            _settingsService.UpdateLastColorDepth(currentMode, bpc);
            _settingsService.UpdateColorFormat(currentMode, format);
        }
        else
        {
            _liveColorDepth = 0;
            _liveColorFormat = "RGB";
        }

        // Update top live status strip
        string activeName = _settingsService.GetDisplayName(currentMode);
        string activeTitle = string.IsNullOrEmpty(activeName)
            ? (currentMode == DisplayMode.Primary ? "Primary Display" : "External Display")
            : activeName;

        LiveStatusPrimaryText.Text = activeTitle;
        LiveStatusDot.Fill = currentMode == DisplayMode.Primary ? BrushGreen : BrushAmber;

        var details = new List<string>();
        if (_liveResolution.Width > 0 && _liveResolution.Height > 0)
            details.Add($"{_liveResolution.Width}×{_liveResolution.Height}");
        if (_liveRefreshRate > 0)
            details.Add($"{_liveRefreshRate} Hz");
        if (_liveColorDepth > 0)
            details.Add($"{_liveColorDepth}-bit {_liveColorFormat}");
        string activeConnLabel = BandwidthCalculator.GetConnectorShortLabel(_settingsService.GetConnector(currentMode));
        if (!string.IsNullOrEmpty(activeConnLabel))
            details.Add(activeConnLabel);

        LiveStatusDetailsText.Text = details.Count > 0 ? " · " + string.Join(" · ", details) : string.Empty;

        // Update card headers, active borders, badges, bandwidth meters, and action buttons
        UpdateCardHeader(DisplayMode.Primary, currentMode == DisplayMode.Primary);
        UpdateCardHeader(DisplayMode.Secondary, currentMode == DisplayMode.Secondary);
        UpdateBandwidthMeters();
        UpdateCardActionButtons();
    }

    private void UpdateCardHeader(DisplayMode mode, bool isActive)
    {
        bool isPrimary = mode == DisplayMode.Primary;
        var cardBorder = isPrimary ? PrimaryCardBorder : ExternalCardBorder;
        var nameLabel = isPrimary ? PrimaryDisplayNameText : ExternalDisplayNameText;
        var metaLabel = isPrimary ? PrimaryMetaText : ExternalMetaText;
        var connPill = isPrimary ? PrimaryConnectorPill : ExternalConnectorPill;
        var connText = isPrimary ? PrimaryConnectorText : ExternalConnectorText;
        var statusBadge = isPrimary ? PrimaryStatusBadge : ExternalStatusBadge;
        var statusBadgeText = isPrimary ? PrimaryStatusBadgeText : ExternalStatusBadgeText;

        // Highlight active card with accent border
        if (isActive)
        {
            cardBorder.SetResourceReference(Border.BorderBrushProperty, "SystemAccentColorPrimaryBrush");
            cardBorder.BorderThickness = new Thickness(1.5);
            statusBadge.Appearance = ControlAppearance.Success;
            statusBadgeText.Text = "Active";
        }
        else
        {
            cardBorder.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            cardBorder.BorderThickness = new Thickness(1);
            statusBadge.Appearance = ControlAppearance.Secondary;
            statusBadgeText.Text = "Standby";
        }

        string name = _settingsService.GetDisplayName(mode);
        string fallback = isPrimary ? "Primary Display" : "External Display";
        nameLabel.Text = string.IsNullOrEmpty(name) ? fallback : name;
        nameLabel.ToolTip = string.IsNullOrEmpty(name) ? null : name;

        var (w, h) = isActive && _liveResolution.Width > 0
            ? _liveResolution
            : _settingsService.GetResolution(mode);

        var connector = _settingsService.GetConnector(mode);
        string connShort = BandwidthCalculator.GetConnectorShortLabel(connector);
        if (!string.IsNullOrEmpty(connShort))
        {
            connText.Text = connShort;
            connPill.ToolTip = connector switch
            {
                DisplayConnectorType.Hdmi => "Connected via HDMI (HDMI 2.0: 18 Gbps · HDMI 2.1: 40–48 Gbps)",
                DisplayConnectorType.DisplayPort => "Connected via DisplayPort (DP 1.4: 25.9 Gbps · DP 2.1 UHBR13.5: 52.2 Gbps usable payload)",
                DisplayConnectorType.Internal => "Built-in internal display panel",
                _ => null
            };
            connPill.Visibility = Visibility.Visible;
        }
        else
        {
            connPill.ToolTip = null;
            connPill.Visibility = Visibility.Collapsed;
        }

        if (w > 0 && h > 0)
        {
            string format = _settingsService.GetColorFormat(mode);
            metaLabel.Text = $"{w}×{h} · {format}";
        }
        else
        {
            metaLabel.Text = "Switch once to detect resolution";
        }
    }

    private void UpdateBandwidthMeters()
    {
        var currentMode = _displayService.GetCurrentMode();
        _primaryEstimate = ComputeCardEstimate(DisplayMode.Primary, currentMode == DisplayMode.Primary, out double? primaryLiveGbps);
        _externalEstimate = ComputeCardEstimate(DisplayMode.Secondary, currentMode == DisplayMode.Secondary, out double? externalLiveGbps);

        RenderCardBandwidth(
            DisplayMode.Primary,
            _primaryEstimate,
            primaryLiveGbps,
            currentMode == DisplayMode.Primary);

        RenderCardBandwidth(
            DisplayMode.Secondary,
            _externalEstimate,
            externalLiveGbps,
            currentMode == DisplayMode.Secondary);
    }

    private BandwidthEstimate? ComputeCardEstimate(DisplayMode mode, bool isActive, out double? liveGbps)
    {
        liveGbps = null;

        var (w, h) = isActive && _liveResolution.Width > 0
            ? _liveResolution
            : _settingsService.GetResolution(mode);

        if (w <= 0 || h <= 0)
            return null;

        var connector = _settingsService.GetConnector(mode);
        string colorFormat = isActive && !string.IsNullOrEmpty(_liveColorFormat)
            ? _liveColorFormat
            : _settingsService.GetColorFormat(mode);

        int selectedHz = _settingsService.GetPreferredHz(mode);
        int effectiveHz = ResolveEffectiveHz(mode, selectedHz, isActive);

        int selectedBpc = _settingsService.GetPreferredColorDepth(mode);
        int effectiveBpc = ResolveEffectiveBpc(mode, selectedBpc, isActive);

        if (isActive && _liveRefreshRate > 0)
        {
            int liveBpc = _liveColorDepth > 0 ? _liveColorDepth : effectiveBpc;
            var liveEst = BandwidthCalculator.Calculate(w, h, _liveRefreshRate, liveBpc, colorFormat, connector);
            liveGbps = liveEst?.Gbps;
        }

        return BandwidthCalculator.Calculate(w, h, effectiveHz, effectiveBpc, colorFormat, connector);
    }

    private int ResolveEffectiveHz(DisplayMode mode, int preferredHz, bool isActive)
    {
        var rates = _settingsService.GetAvailableHz(mode);
        if (preferredHz > 0)
        {
            if (rates.Count > 0)
            {
                int match = rates.FirstOrDefault(r => r <= preferredHz);
                if (match > 0) return match;
            }
            return preferredHz;
        }

        if (rates.Count > 0)
            return rates.Max();

        return isActive ? _liveRefreshRate : 0;
    }

    private int ResolveEffectiveBpc(DisplayMode mode, int preferredBpc, bool isActive)
    {
        if (preferredBpc > 0)
            return preferredBpc;

        if (isActive && _liveColorDepth > 0)
            return _liveColorDepth;

        int last = _settingsService.GetLastColorDepth(mode);
        return last > 0 ? last : 8;
    }

    private void RenderCardBandwidth(
        DisplayMode mode,
        BandwidthEstimate? estimate,
        double? liveGbps,
        bool isActive)
    {
        bool isPrimary = mode == DisplayMode.Primary;
        var box = isPrimary ? PrimaryBandwidthBox : ExternalBandwidthBox;
        var contentPanel = isPrimary ? PrimaryBandwidthContent : ExternalBandwidthContent;
        var emptyText = isPrimary ? PrimaryBandwidthEmptyText : ExternalBandwidthEmptyText;
        var badge = isPrimary ? PrimaryBandwidthBadge : ExternalBandwidthBadge;
        var badgeText = isPrimary ? PrimaryBandwidthBadgeText : ExternalBandwidthBadgeText;
        var badgeIcon = isPrimary ? PrimaryBandwidthBadgeIcon : ExternalBandwidthBadgeIcon;
        var valueText = isPrimary ? PrimaryBandwidthValueText : ExternalBandwidthValueText;
        var deltaText = isPrimary ? PrimaryBandwidthDeltaText : ExternalBandwidthDeltaText;
        var summaryText = isPrimary ? PrimaryBandwidthSummaryText : ExternalBandwidthSummaryText;

        if (estimate == null)
        {
            contentPanel.Visibility = Visibility.Collapsed;
            badge.Visibility = Visibility.Collapsed;
            badge.ToolTip = null;
            box.ToolTip = null;
            emptyText.Visibility = Visibility.Visible;
            return;
        }

        contentPanel.Visibility = Visibility.Visible;
        emptyText.Visibility = Visibility.Collapsed;

        var (fgBrush, bgBrush) = GetSeverityBrushes(estimate.Severity);
        badge.Background = bgBrush;
        badgeText.Foreground = fgBrush;
        badgeIcon.Foreground = fgBrush;
        badgeText.Text = estimate.StatusText;
        badge.Visibility = Visibility.Visible;

        badge.ToolTip = BuildBandwidthTooltip(estimate, fgBrush);
        box.ToolTip = BuildBandwidthTooltip(estimate, fgBrush);

        valueText.Text = $"{estimate.Gbps:F1} Gbps";
        summaryText.Text = estimate.SummaryText;

        // Show live delta on the active card when selected settings differ from current output
        if (isActive && liveGbps.HasValue && liveGbps.Value > 0.1 && Math.Abs(estimate.Gbps - liveGbps.Value) >= 0.3)
        {
            double diffPct = (estimate.Gbps - liveGbps.Value) / liveGbps.Value * 100.0;
            string sign = diffPct > 0 ? "+" : "";
            deltaText.Text = $"{sign}{diffPct:F0}% vs live";
            deltaText.Foreground = diffPct < 0 ? BrushGreen : BrushAmber;
            deltaText.Visibility = Visibility.Visible;
        }
        else
        {
            deltaText.Visibility = Visibility.Collapsed;
        }

        RenderGaugeBar(mode, estimate);
    }

    private void RenderGaugeBar(DisplayMode mode, BandwidthEstimate? estimate)
    {
        bool isPrimary = mode == DisplayMode.Primary;
        var host = isPrimary ? PrimaryGaugeHost : ExternalGaugeHost;
        var fill = isPrimary ? PrimaryGaugeFill : ExternalGaugeFill;
        var ticksCanvas = isPrimary ? PrimaryGaugeTicksCanvas : ExternalGaugeTicksCanvas;
        var labelsCanvas = isPrimary ? PrimaryGaugeLabelsCanvas : ExternalGaugeLabelsCanvas;

        ticksCanvas.Children.Clear();
        labelsCanvas.Children.Clear();

        double totalWidth = host.ActualWidth;
        if (estimate == null || totalWidth <= 10)
        {
            fill.Width = 0;
            return;
        }

        var (fgBrush, _) = GetSeverityBrushes(estimate.Severity);
        fill.Background = fgBrush;
        fill.Width = Math.Max(4, totalWidth * estimate.FillRatio);

        // Origin "0" label
        var zeroLabel = CreateScaleLabel("0");
        Canvas.SetLeft(zeroLabel, 0);
        Canvas.SetTop(zeroLabel, 0);
        labelsCanvas.Children.Add(zeroLabel);

        double lastRight = 14;
        foreach (var tick in estimate.Ticks)
        {
            if (tick.PositionRatio <= 0.02 || tick.PositionRatio >= 0.99)
                continue;

            double x = totalWidth * tick.PositionRatio;

            var line = new System.Windows.Shapes.Rectangle
            {
                Width = 1.5,
                Height = 10,
                Fill = TickLineBrush
            };
            Canvas.SetLeft(line, x - 0.75);
            Canvas.SetTop(line, 0);
            ticksCanvas.Children.Add(line);

            var label = CreateScaleLabel(tick.Label);
            label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            double labelW = label.DesiredSize.Width;
            double left = Math.Clamp(x - (labelW / 2.0), lastRight + 4, Math.Max(0, totalWidth - labelW));

            if (left + labelW <= totalWidth + 1 && left >= lastRight + 2)
            {
                Canvas.SetLeft(label, left);
                Canvas.SetTop(label, 0);
                labelsCanvas.Children.Add(label);
                lastRight = left + labelW;
            }
        }
    }

    private static StackPanel BuildBandwidthTooltip(BandwidthEstimate estimate, SolidColorBrush accentBrush)
    {
        var panel = new StackPanel { MaxWidth = 340 };

        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = estimate.ExplanationTitle,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = accentBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });

        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = estimate.ExplanationBody,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        });

        return panel;
    }

    private System.Windows.Controls.TextBlock CreateScaleLabel(string text)
    {
        var tb = new System.Windows.Controls.TextBlock
        {
            Text = text,
            FontSize = 10.5
        };
        tb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return tb;
    }

    private static (SolidColorBrush Foreground, SolidColorBrush BadgeBackground) GetSeverityBrushes(BandwidthSeverity severity) => severity switch
    {
        BandwidthSeverity.Comfortable => (BrushGreen, BadgeBgGreen),
        BandwidthSeverity.NearLimit => (BrushAmber, BadgeBgAmber),
        BandwidthSeverity.High => (BrushOrange, BadgeBgOrange),
        BandwidthSeverity.DscRequired => (BrushRed, BadgeBgRed),
        BandwidthSeverity.DscInfo => (BrushIndigo, BadgeBgIndigo),
        _ => (BrushIndigo, BadgeBgIndigo)
    };

    private void PrimaryGaugeHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderGaugeBar(DisplayMode.Primary, _primaryEstimate);
    }

    private void ExternalGaugeHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderGaugeBar(DisplayMode.Secondary, _externalEstimate);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // Re-layout bandwidth gauge ticks & fill after DPI scale changes
        Dispatcher.BeginInvoke(() =>
        {
            RenderGaugeBar(DisplayMode.Primary, _primaryEstimate);
            RenderGaugeBar(DisplayMode.Secondary, _externalEstimate);
        });
    }

    private void UpdateCardActionButtons()
    {
        var currentMode = _displayService.GetCurrentMode();
        UpdateSingleCardActionButton(DisplayMode.Primary, PrimaryCardActionButton, currentMode == DisplayMode.Primary);
        UpdateSingleCardActionButton(DisplayMode.Secondary, ExternalCardActionButton, currentMode == DisplayMode.Secondary);
    }

    private void UpdateSingleCardActionButton(DisplayMode mode, Wpf.Ui.Controls.Button button, bool isActive)
    {
        if (isActive)
        {
            int preferredHz = _settingsService.GetPreferredHz(mode);
            int targetHz = ResolveEffectiveHz(mode, preferredHz, isActive: true);
            int preferredBpc = _settingsService.GetPreferredColorDepth(mode);

            bool hzPending = targetHz > 0 && _liveRefreshRate > 0 && targetHz != _liveRefreshRate;
            bool bpcPending = _colorService.IsAvailable && preferredBpc > 0 && _liveColorDepth > 0 && preferredBpc != _liveColorDepth;
            bool hasPending = hzPending || bpcPending;

            button.Content = hasPending ? "Apply Changes" : "Apply Preferred";
            button.Appearance = hasPending ? ControlAppearance.Primary : ControlAppearance.Secondary;
            button.Icon = new SymbolIcon(hasPending ? SymbolRegular.Checkmark24 : SymbolRegular.Gauge24);
            if (hasPending)
            {
                button.Foreground = System.Windows.Media.Brushes.White;
            }
            else
            {
                button.ClearValue(ForegroundProperty);
            }
        }
        else
        {
            button.Content = mode == DisplayMode.Primary ? "Switch to Primary" : "Switch to External";
            button.Appearance = ControlAppearance.Secondary;
            button.Icon = new SymbolIcon(SymbolRegular.DesktopArrowRight24);
            button.ClearValue(ForegroundProperty);
        }
    }

    private void LoadAudioDevices()
    {
        _isLoadingDevices = true;

        try
        {
            PrimaryAudioCombo.Items.Clear();
            SecondaryAudioCombo.Items.Clear();

            var activeDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            foreach (var device in devices)
            {
                PrimaryAudioCombo.Items.Add(device.FriendlyName);
                SecondaryAudioCombo.Items.Add(device.FriendlyName);
                activeDevices.Add(device.FriendlyName);
            }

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

        string device = (PrimaryAudioCombo.SelectedItem.ToString() ?? "").Replace(" (offline)", "");
        _settingsService.PrimaryDevice = device;
        _settingsService.Save();
    }

    private void SecondaryAudioCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingDevices || SecondaryAudioCombo.SelectedItem == null) return;

        string device = (SecondaryAudioCombo.SelectedItem.ToString() ?? "").Replace(" (offline)", "");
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

        combo.SelectedItem = options.FirstOrDefault(o => o.Hz == savedHz) ?? options[0];

        combo.ToolTip = (availableRates.Count == 0 && !isActive)
            ? $"Switch to {profileLabel} display once to detect supported refresh rates"
            : "Preferred refresh rate for this display (Auto = highest available)";
    }

    private void PrimaryRefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingRefreshRates || PrimaryRefreshRateCombo.SelectedItem is not RefreshRateOption option)
            return;

        _settingsService.PrimaryMaxHz = option.Hz;
        _settingsService.Save();
        UpdateBandwidthMeters();
        UpdateCardActionButtons();
    }

    private void ExternalRefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingRefreshRates || ExternalRefreshRateCombo.SelectedItem is not RefreshRateOption option)
            return;

        _settingsService.ExternalMaxHz = option.Hz;
        _settingsService.Save();
        UpdateBandwidthMeters();
        UpdateCardActionButtons();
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
        combo.ToolTip = "Output color depth via NVIDIA driver. 10-bit is the sweet spot (smooth gradients, ~20% less HDMI bandwidth than 12-bit). Click the info icon above for visual examples.";
    }

    private void ColorDepthGuide_Click(object sender, RoutedEventArgs e)
    {
        var guide = new ColorDepthGuideWindow
        {
            Owner = this
        };
        guide.ShowDialog();
    }

    private void PrimaryColorDepthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingColorDepths || PrimaryColorDepthCombo.SelectedItem is not ColorDepthOption option)
            return;

        _settingsService.PrimaryColorDepth = option.BitsPerChannel;
        _settingsService.Save();
        UpdateBandwidthMeters();
        UpdateCardActionButtons();
    }

    private void ExternalColorDepthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingColorDepths || ExternalColorDepthCombo.SelectedItem is not ColorDepthOption option)
            return;

        _settingsService.ExternalColorDepth = option.BitsPerChannel;
        _settingsService.Save();
        UpdateBandwidthMeters();
        UpdateCardActionButtons();
    }

    private void PrimaryCardAction_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        if (_displayService.GetCurrentMode() == DisplayMode.Primary)
        {
            app.ApplyPreferredRefreshRate();
        }
        else
        {
            app.ToggleDisplay();
        }
    }

    private void ExternalCardAction_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)System.Windows.Application.Current;
        if (_displayService.GetCurrentMode() == DisplayMode.Secondary)
        {
            app.ApplyPreferredRefreshRate();
        }
        else
        {
            app.ToggleDisplay();
        }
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

    private void SetMaxRefreshShortcut_Click(object sender, RoutedEventArgs e)
    {
        EditShortcut("Apply Preferred Display",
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

    private static string GetShortcutString(ModifierKeys modifiers, Key key)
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
}
