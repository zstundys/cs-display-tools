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
    private bool _isLoadingSettings;

    private BandwidthEstimate? _primaryEstimate;
    private BandwidthEstimate? _externalEstimate;
    private double? _primaryLiveGbps;
    private double? _externalLiveGbps;
    private int _liveRefreshRate;
    private int _liveColorDepth;
    private string _liveColorFormat = "RGB";
    private string _liveDynamicRange = "Full";
    private bool _liveHdrEnabled;
    private double _liveBlankingFactor;
    private (int Width, int Height) _liveResolution;

    private static readonly SolidColorBrush BrushGreen = CreateFrozenBrush(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush BrushAmber = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush BrushOrange = CreateFrozenBrush(0xF9, 0x73, 0x16);
    private static readonly SolidColorBrush BrushRed = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush BrushIndigo = CreateFrozenBrush(0x63, 0x66, 0xF1);

    // Signal anatomy segment colors (consistent across all cards & themes)
    private static readonly SolidColorBrush SegmentBaseBrush = CreateFrozenBrush(0x3B, 0x82, 0xF6);      // Fluent Blue
    private static readonly SolidColorBrush SegmentColorBrush = CreateFrozenBrush(0xA8, 0x55, 0xF7);     // Vivid Violet
    private static readonly SolidColorBrush SegmentOverheadBrush = CreateFrozenBrush(0xEA, 0xB3, 0x08);  // Warm Gold

    // Subtle track capacity zone tints
    private static readonly SolidColorBrush ZoneSafeBrush = CreateFrozenBrush(0x22, 0xC5, 0x5E, 0x1C);
    private static readonly SolidColorBrush ZoneCautionBrush = CreateFrozenBrush(0xF5, 0x9E, 0x0B, 0x26);
    private static readonly SolidColorBrush ZoneDscInfoBrush = CreateFrozenBrush(0x63, 0x66, 0xF1, 0x24);
    private static readonly SolidColorBrush ZoneDangerBrush = CreateFrozenBrush(0xEF, 0x44, 0x44, 0x28);

    private static readonly SolidColorBrush BadgeBgGreen = CreateFrozenBrush(0x22, 0xC5, 0x5E, 0x26);
    private static readonly SolidColorBrush BadgeBgAmber = CreateFrozenBrush(0xF5, 0x9E, 0x0B, 0x26);
    private static readonly SolidColorBrush BadgeBgOrange = CreateFrozenBrush(0xF9, 0x73, 0x16, 0x26);
    private static readonly SolidColorBrush BadgeBgRed = CreateFrozenBrush(0xEF, 0x44, 0x44, 0x26);
    private static readonly SolidColorBrush BadgeBgIndigo = CreateFrozenBrush(0x63, 0x66, 0xF1, 0x26);

    private static readonly SolidColorBrush TickLineBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF, 0x88);
    private static readonly SolidColorBrush LiveMarkerBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF, 0xE6);
    private static readonly SolidColorBrush SegmentDividerBrush = CreateFrozenBrush(0x00, 0x00, 0x00, 0x45);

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
        _isLoadingSettings = true;
        try
        {
            StartupToggle.IsChecked = TrayService.IsRunOnStartupEnabled();
            UpdateShortcutButtons();
        }
        finally
        {
            _isLoadingSettings = false;
        }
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

        var telemetry = _displayService.GetActiveSignalTelemetry();
        _liveHdrEnabled = telemetry.HdrEnabled;
        _liveBlankingFactor = telemetry.BlankingFactor;
        _settingsService.UpdateHdrEnabled(currentMode, telemetry.HdrEnabled);
        if (telemetry.BlankingFactor >= 1.0)
            _settingsService.UpdateBlankingFactor(currentMode, telemetry.BlankingFactor);

        if (_colorService.IsAvailable)
        {
            var (bpc, format, dynamicRange) = _colorService.GetCurrentColorInfo();
            _liveColorDepth = bpc > 0 ? bpc : telemetry.BitsPerColorChannel;
            _liveColorFormat = format;
            _liveDynamicRange = dynamicRange;
            _settingsService.UpdateLastColorDepth(currentMode, _liveColorDepth);
            _settingsService.UpdateColorFormat(currentMode, format);
            _settingsService.UpdateDynamicRange(currentMode, dynamicRange);
        }
        else
        {
            _liveColorDepth = telemetry.BitsPerColorChannel;
            _liveColorFormat = telemetry.ColorFormat;
            _liveDynamicRange = "Full";
            if (_liveColorDepth > 0)
            {
                _settingsService.UpdateLastColorDepth(currentMode, _liveColorDepth);
                _settingsService.UpdateColorFormat(currentMode, _liveColorFormat);
            }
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
        details.Add(_liveHdrEnabled ? "HDR" : "SDR");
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
        _primaryEstimate = ComputeCardEstimate(DisplayMode.Primary, currentMode == DisplayMode.Primary, out _primaryLiveGbps);
        _externalEstimate = ComputeCardEstimate(DisplayMode.Secondary, currentMode == DisplayMode.Secondary, out _externalLiveGbps);

        RenderCardBandwidth(
            DisplayMode.Primary,
            _primaryEstimate,
            _primaryLiveGbps,
            currentMode == DisplayMode.Primary);

        RenderCardBandwidth(
            DisplayMode.Secondary,
            _externalEstimate,
            _externalLiveGbps,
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
        string dynamicRange = isActive && !string.IsNullOrEmpty(_liveDynamicRange)
            ? _liveDynamicRange
            : _settingsService.GetDynamicRange(mode);
        bool? hdrEnabled = isActive
            ? _liveHdrEnabled
            : _settingsService.GetHdrEnabled(mode);
        double blankingFactor = isActive && _liveBlankingFactor >= 1.0
            ? _liveBlankingFactor
            : _settingsService.GetBlankingFactor(mode);

        int selectedHz = _settingsService.GetPreferredHz(mode);
        int effectiveHz = ResolveEffectiveHz(mode, selectedHz, isActive);

        int selectedBpc = _settingsService.GetPreferredColorDepth(mode);
        int effectiveBpc = ResolveEffectiveBpc(mode, selectedBpc, isActive);

        if (isActive && _liveRefreshRate > 0)
        {
            int liveBpc = _liveColorDepth > 0 ? _liveColorDepth : effectiveBpc;
            var liveEst = BandwidthCalculator.Calculate(
                w, h, _liveRefreshRate, liveBpc, colorFormat, connector, dynamicRange, hdrEnabled, blankingFactor);
            liveGbps = liveEst?.Gbps;
        }

        return BandwidthCalculator.Calculate(
            w, h, effectiveHz, effectiveBpc, colorFormat, connector, dynamicRange, hdrEnabled, blankingFactor);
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
        var dscText = isPrimary ? PrimaryBandwidthDscText : ExternalBandwidthDscText;
        var deltaText = isPrimary ? PrimaryBandwidthDeltaText : ExternalBandwidthDeltaText;
        var summaryText = isPrimary ? PrimaryBandwidthSummaryText : ExternalBandwidthSummaryText;
        var legendPanel = isPrimary ? PrimaryBandwidthLegendPanel : ExternalBandwidthLegendPanel;

        if (estimate == null)
        {
            contentPanel.Visibility = Visibility.Collapsed;
            badge.Visibility = Visibility.Collapsed;
            badge.ToolTip = null;
            box.ToolTip = null;
            legendPanel.Children.Clear();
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

        // Compact DSC wire-rate callout when DSC compression is active
        if (estimate.DscWireGbps.HasValue)
        {
            dscText.Text = $"~{estimate.DscWireGbps.Value:F1}G on wire (DSC)";
            dscText.Visibility = Visibility.Visible;
        }
        else
        {
            dscText.Visibility = Visibility.Collapsed;
        }

        // Show live delta on the active card when selected settings differ from current output
        bool showLiveDiff = isActive && liveGbps.HasValue && liveGbps.Value > 0.1 && Math.Abs(estimate.Gbps - liveGbps.Value) >= 0.3;
        if (showLiveDiff)
        {
            double diffPct = (estimate.Gbps - liveGbps!.Value) / liveGbps.Value * 100.0;
            string sign = diffPct > 0 ? "+" : "";
            deltaText.Text = $"{sign}{diffPct:F0}% vs live";
            deltaText.Foreground = diffPct < 0 ? BrushGreen : BrushAmber;
            deltaText.Visibility = Visibility.Visible;
        }
        else
        {
            deltaText.Visibility = Visibility.Collapsed;
        }

        // Compact 3-item dot legend beneath the gauge
        RenderLegend(legendPanel, estimate);

        RenderGaugeBar(mode, estimate, showLiveDiff ? liveGbps : null);
    }

    private void RenderLegend(WrapPanel legendPanel, BandwidthEstimate estimate)
    {
        legendPanel.Children.Clear();
        legendPanel.Children.Add(CreateLegendChip(SegmentBaseBrush, estimate.BaseSegment));
        if (estimate.ColorDepthSegment != null)
        {
            legendPanel.Children.Add(CreateLegendChip(SegmentColorBrush, estimate.ColorDepthSegment));
        }
        legendPanel.Children.Add(CreateLegendChip(SegmentOverheadBrush, estimate.OverheadSegment));
    }

    private StackPanel CreateLegendChip(SolidColorBrush dotBrush, BandwidthSegment segment)
    {
        var chip = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 0, 12, 0),
            Cursor = System.Windows.Input.Cursors.Help,
            Background = System.Windows.Media.Brushes.Transparent
        };
        ToolTipService.SetInitialShowDelay(chip, 100);
        ToolTipService.SetShowDuration(chip, 30000);
        chip.ToolTip = BuildSegmentTooltip(segment, dotBrush);

        chip.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = dotBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 5, 0)
        });

        var text = new System.Windows.Controls.TextBlock
        {
            Text = segment.LegendText,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        chip.Children.Add(text);

        return chip;
    }

    private void RenderGaugeBar(DisplayMode mode, BandwidthEstimate? estimate, double? liveComparisonGbps)
    {
        bool isPrimary = mode == DisplayMode.Primary;
        var host = isPrimary ? PrimaryGaugeHost : ExternalGaugeHost;
        var zonesCanvas = isPrimary ? PrimaryGaugeZonesCanvas : ExternalGaugeZonesCanvas;
        var fillClip = isPrimary ? PrimaryGaugeFillClip : ExternalGaugeFillClip;
        var segmentsPanel = isPrimary ? PrimaryGaugeSegmentsPanel : ExternalGaugeSegmentsPanel;
        var ticksCanvas = isPrimary ? PrimaryGaugeTicksCanvas : ExternalGaugeTicksCanvas;
        var labelsCanvas = isPrimary ? PrimaryGaugeLabelsCanvas : ExternalGaugeLabelsCanvas;

        zonesCanvas.Children.Clear();
        segmentsPanel.Children.Clear();
        ticksCanvas.Children.Clear();
        labelsCanvas.Children.Clear();

        double totalWidth = host.ActualWidth;
        if (estimate == null || totalWidth <= 10)
        {
            fillClip.Width = 0;
            return;
        }

        // 1. Subtle tinted capacity zones on track behind the bar
        foreach (var zone in estimate.TrackZones)
        {
            double x0 = totalWidth * zone.StartRatio;
            double w = Math.Max(0, totalWidth * (zone.EndRatio - zone.StartRatio));
            if (w <= 0.5) continue;

            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = w,
                Height = 12,
                Fill = GetTrackZoneBrush(zone.Kind)
            };
            Canvas.SetLeft(rect, x0);
            Canvas.SetTop(rect, 0);
            zonesCanvas.Children.Add(rect);
        }

        // 2. Stacked 3-segment anatomy bar with per-segment hover tooltips
        double fillWidth = Math.Max(6, totalWidth * estimate.FillRatio);
        fillClip.Width = fillWidth;

        double baseW = fillWidth * estimate.BaseSegment.ShareOfTotal;
        double colorW = estimate.ColorDepthSegment != null
            ? fillWidth * estimate.ColorDepthSegment.ShareOfTotal
            : 0;
        double overheadW = Math.Max(0, fillWidth - baseW - colorW);

        segmentsPanel.Children.Add(CreateGaugeSegment(baseW, SegmentBaseBrush, estimate.BaseSegment, hasLeftDivider: false));
        if (estimate.ColorDepthSegment != null && colorW > 0.5)
        {
            segmentsPanel.Children.Add(CreateGaugeSegment(colorW, SegmentColorBrush, estimate.ColorDepthSegment, hasLeftDivider: true));
        }
        if (overheadW > 0.5)
        {
            segmentsPanel.Children.Add(CreateGaugeSegment(overheadW, SegmentOverheadBrush, estimate.OverheadSegment, hasLeftDivider: true));
        }

        // 3. Threshold tick marks & scale labels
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
                Height = 12,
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

        // 4. Live ghost hairline marker when previewing a different setting on the active display
        if (liveComparisonGbps.HasValue && estimate.MaxScaleGbps > 0)
        {
            double liveRatio = Math.Clamp(liveComparisonGbps.Value / estimate.MaxScaleGbps, 0.02, 0.99);
            double lx = totalWidth * liveRatio;

            var liveLine = new System.Windows.Shapes.Rectangle
            {
                Width = 2,
                Height = 16,
                RadiusX = 1,
                RadiusY = 1,
                Fill = LiveMarkerBrush
            };
            Canvas.SetLeft(liveLine, lx - 1);
            Canvas.SetTop(liveLine, -2);
            ticksCanvas.Children.Add(liveLine);
        }
    }

    private static Border CreateGaugeSegment(
        double width,
        SolidColorBrush fillBrush,
        BandwidthSegment segment,
        bool hasLeftDivider)
    {
        var border = new Border
        {
            Width = Math.Max(1, width),
            Height = 12,
            Background = fillBrush,
            BorderBrush = hasLeftDivider ? SegmentDividerBrush : null,
            BorderThickness = hasLeftDivider ? new Thickness(1, 0, 0, 0) : new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Help
        };
        ToolTipService.SetInitialShowDelay(border, 100);
        ToolTipService.SetShowDuration(border, 30000);
        border.ToolTip = BuildSegmentTooltip(segment, fillBrush);
        return border;
    }

    private static SolidColorBrush GetTrackZoneBrush(TrackZoneKind kind) => kind switch
    {
        TrackZoneKind.Safe => ZoneSafeBrush,
        TrackZoneKind.Caution => ZoneCautionBrush,
        TrackZoneKind.DscInfo => ZoneDscInfoBrush,
        TrackZoneKind.Danger => ZoneDangerBrush,
        _ => ZoneSafeBrush
    };

    private static StackPanel BuildSegmentTooltip(BandwidthSegment segment, SolidColorBrush accentBrush)
    {
        var panel = new StackPanel { MaxWidth = 340 };

        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = segment.TooltipTitle,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = accentBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });

        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = segment.TooltipBody,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        });

        return panel;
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
        bool showLive = _displayService.GetCurrentMode() == DisplayMode.Primary
            && _primaryEstimate != null && _primaryLiveGbps.HasValue
            && Math.Abs(_primaryEstimate.Gbps - _primaryLiveGbps.Value) >= 0.3;
        RenderGaugeBar(DisplayMode.Primary, _primaryEstimate, showLive ? _primaryLiveGbps : null);
    }

    private void ExternalGaugeHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool showLive = _displayService.GetCurrentMode() == DisplayMode.Secondary
            && _externalEstimate != null && _externalLiveGbps.HasValue
            && Math.Abs(_externalEstimate.Gbps - _externalLiveGbps.Value) >= 0.3;
        RenderGaugeBar(DisplayMode.Secondary, _externalEstimate, showLive ? _externalLiveGbps : null);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // Re-layout bandwidth gauge ticks & fill after DPI scale changes
        Dispatcher.BeginInvoke(() =>
        {
            UpdateBandwidthMeters();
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
            var otherMode = currentMode == DisplayMode.Primary ? DisplayMode.Secondary : DisplayMode.Primary;
            var (activeTarget, otherTarget) = _displayService.GetDisplayTargets();

            var liveDepths = _colorService.GetSupportedColorDepths(null, activeTarget.MaxEdidColorDepthBpc);
            if (liveDepths.Count > 0)
            {
                _settingsService.UpdateAvailableColorDepths(currentMode, liveDepths);
            }

            if (otherTarget.MaxEdidColorDepthBpc >= 8)
            {
                var otherEdidDepths = DisplayService.BuildColorDepthListFromMax(otherTarget.MaxEdidColorDepthBpc);
                _settingsService.UpdateAvailableColorDepths(otherMode, otherEdidDepths);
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

        var depths = availableDepths
            .Where(b => b is 8 or 10 or 12)
            .Distinct()
            .OrderByDescending(b => b)
            .ToList();

        // Only add selectable depths actually supported by the display (if unknown/disconnected,
        // keep only Auto + valid saved depth so we never invent unsupported options)
        if (depths.Count == 0 && savedBpc is 8 or 10 or 12)
        {
            depths.Add(savedBpc);
        }

        foreach (int bpc in depths)
        {
            options.Add(new ColorDepthOption(bpc));
        }

        foreach (var option in options)
        {
            combo.Items.Add(option);
        }

        combo.SelectedItem = options.FirstOrDefault(o => o.BitsPerChannel == savedBpc) ?? options[0];
        combo.ToolTip = depths.Count > 0
            ? "Supported output color depths detected from monitor EDID & NVIDIA driver. 10-bit is the sweet spot. Click the info icon above for visual examples."
            : "Switch to this display once to detect its supported color depths.";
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
        if (_isLoadingSettings) return;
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
