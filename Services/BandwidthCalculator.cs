namespace DisplayRefreshRate.Services;

public enum DisplayConnectorType
{
    Unknown = 0,
    Hdmi = 1,
    DisplayPort = 2,
    Internal = 3
}

public enum BandwidthSeverity
{
    Unknown = 0,
    Comfortable = 1,
    NearLimit = 2,
    High = 3,
    DscRequired = 4,
    DscInfo = 5
}

public enum TrackZoneKind
{
    Safe = 0,
    Caution = 1,
    DscInfo = 2,
    Danger = 3
}

public sealed record BandwidthTick(double Gbps, string Label, double PositionRatio);

public sealed record BandwidthTrackZone(double StartRatio, double EndRatio, TrackZoneKind Kind);

public sealed record BandwidthSegment(
    string ShortLabel,
    string LegendText,
    double Gbps,
    double ShareOfTotal,
    string TooltipTitle,
    string TooltipBody);

public sealed record BandwidthEstimate(
    double Gbps,
    double MaxScaleGbps,
    double FillRatio,
    string StatusText,
    BandwidthSeverity Severity,
    string SummaryText,
    string ExplanationTitle,
    string ExplanationBody,
    double? DscWireGbps,
    double PixelClockMHz,
    double BlankingPercent,
    bool IsHardwareBlanking,
    BandwidthSegment BaseSegment,
    BandwidthSegment? ColorDepthSegment,
    BandwidthSegment OverheadSegment,
    IReadOnlyList<BandwidthTrackZone> TrackZones,
    IReadOnlyList<BandwidthTick> Ticks);

public static class BandwidthCalculator
{
    public static BandwidthEstimate? Calculate(
        int width,
        int height,
        int refreshRateHz,
        int bitsPerChannel,
        string? colorFormat,
        DisplayConnectorType connector,
        string? dynamicRange = null,
        bool? hdrEnabled = null,
        double measuredBlankingFactor = 0)
    {
        if (width <= 0 || height <= 0 || refreshRateHz <= 0)
            return null;

        int effectiveBpc = bitsPerChannel > 0 ? bitsPerChannel : 8;
        int baseBpc = Math.Min(effectiveBpc, 8);
        int extraBpc = Math.Max(0, effectiveBpc - 8);

        string formatLabel = NormalizeColorFormat(colorFormat);
        double channelsPerPixel = GetChannelsPerPixel(formatLabel);
        double activePixelsPerSec = width * (double)height * refreshRateHz;

        bool isHardwareBlanking = measuredBlankingFactor >= 1.0 && measuredBlankingFactor <= 1.65;
        double blankingFactor;
        double lineCodingFactor;

        if (connector == DisplayConnectorType.Hdmi)
        {
            // Standard CTA-861 TV timings use ~1.19x blanking up to 120Hz; >120Hz PC modes use ~1.10x.
            // HDMI 2.1 FRL uses 16b/18b line coding (1.125x overhead) so Gbps maps directly to 18G/40G/48G port specs.
            blankingFactor = isHardwareBlanking
                ? measuredBlankingFactor
                : (refreshRateHz <= 120 ? 1.19 : 1.10);
            lineCodingFactor = 1.125;
        }
        else
        {
            // DisplayPort / Internal: net video payload compared against DP 1.4 (25.92G) / DP 2.1 (52.22G) usable capacity.
            blankingFactor = isHardwareBlanking ? measuredBlankingFactor : 1.06;
            lineCodingFactor = 1.0;
        }

        double baseVideoGbps = activePixelsPerSec * (baseBpc * channelsPerPixel) / 1_000_000_000.0;
        double extraColorGbps = activePixelsPerSec * (extraBpc * channelsPerPixel) / 1_000_000_000.0;
        double totalGbps = activePixelsPerSec * (effectiveBpc * channelsPerPixel) * blankingFactor * lineCodingFactor / 1_000_000_000.0;
        double overheadGbps = Math.Max(0.0, totalGbps - baseVideoGbps - extraColorGbps);
        double pixelClockMHz = activePixelsPerSec * blankingFactor / 1_000_000.0;
        double blankingPct = Math.Max(0.0, (blankingFactor - 1.0) * 100.0);

        double maxScale;
        BandwidthSeverity severity;
        string statusText;
        string explanationTitle;
        string explanationBody;
        double? dscWireGbps = null;
        List<BandwidthTick> ticks;
        List<BandwidthTrackZone> zones;

        if (connector == DisplayConnectorType.Hdmi)
        {
            maxScale = Math.Max(54.0, Math.Ceiling((totalGbps + 4.0) / 4.0) * 4.0);

            if (totalGbps <= 36.0)
            {
                severity = BandwidthSeverity.Comfortable;
                statusText = "Comfortable";
                explanationTitle = "Comfortable HDMI headroom";
                explanationBody =
                    $"At {totalGbps:F1} Gbps, this mode fits well below both 40 Gbps and 48 Gbps HDMI 2.1 ceilings without compression.\n\n" +
                    "• Plenty of blanking-interval margin for Dolby Atmos / eARC audio packets\n" +
                    "• Lowest risk of intermittent audio crackles or signal dropouts";
            }
            else if (totalGbps <= 41.5)
            {
                severity = BandwidthSeverity.NearLimit;
                statusText = "Near 40G Limit";
                explanationTitle = "Near 40 Gbps HDMI 2.1 ceiling";
                explanationBody =
                    $"At {totalGbps:F1} Gbps, this mode sits right at the limit of 40 Gbps HDMI 2.1 TV ports (and uses most of a 48 Gbps port).\n\n" +
                    "• Usually stable on a certified Ultra High Speed (48 Gbps) cable\n" +
                    "• If you hear occasional Dolby Atmos dropouts, try dropping Color Depth (12-bit → 10-bit) or Refresh Rate";
            }
            else if (totalGbps <= 48.0)
            {
                severity = BandwidthSeverity.High;
                statusText = "40–48G (Tight)";
                explanationTitle = "Tight HDMI 2.1 bandwidth (40–48 Gbps)";
                explanationBody =
                    $"At {totalGbps:F1} Gbps, this exceeds 40 Gbps HDMI 2.1 TV ports (triggering DSC compression on those TVs) and runs close to the 48 Gbps maximum.\n\n" +
                    "• Tight blanking intervals and high link rates can cause intermittent Dolby Atmos / HDMI audio cutouts\n" +
                    "• Lowering Color Depth to 10-bit or Refresh Rate to 120 Hz (or lower) frees up significant headroom";
            }
            else
            {
                severity = BandwidthSeverity.DscRequired;
                statusText = "DSC Required";
                dscWireGbps = totalGbps / 3.0;
                explanationTitle = "Exceeds uncompressed HDMI 2.1 (48 Gbps)";
                explanationBody =
                    $"At {totalGbps:F1} Gbps uncompressed (~{dscWireGbps:F1} Gbps on wire with ~3:1 DSC), this mode requires Display Stream Compression even on full 48 Gbps HDMI 2.1 ports.\n\n" +
                    "• While DSC is visually lossless, high-refresh DSC modes over HDMI are the most common trigger for Dolby Atmos / eARC audio dropouts\n" +
                    "• Lowering Refresh Rate (e.g. 120 Hz) or Color Depth (10-bit) avoids DSC";
            }

            ticks =
            [
                new BandwidthTick(18.0, "18G", 18.0 / maxScale),
                new BandwidthTick(40.0, "40G", 40.0 / maxScale),
                new BandwidthTick(48.0, "48G", 48.0 / maxScale)
            ];

            zones =
            [
                new BandwidthTrackZone(0.0, Math.Min(1.0, 36.0 / maxScale), TrackZoneKind.Safe),
                new BandwidthTrackZone(Math.Min(1.0, 36.0 / maxScale), Math.Min(1.0, 48.0 / maxScale), TrackZoneKind.Caution),
                new BandwidthTrackZone(Math.Min(1.0, 48.0 / maxScale), 1.0, TrackZoneKind.Danger)
            ];
        }
        else
        {
            maxScale = Math.Max(56.0, Math.Ceiling((totalGbps + 4.0) / 4.0) * 4.0);

            if (totalGbps <= 23.0)
            {
                severity = BandwidthSeverity.Comfortable;
                statusText = "Comfortable";
                explanationTitle = "Comfortable DisplayPort headroom";
                explanationBody =
                    $"At {totalGbps:F1} Gbps, this mode runs completely uncompressed with plenty of margin under DisplayPort 1.4's 25.9 Gbps usable payload limit.";
            }
            else if (totalGbps <= 25.92)
            {
                severity = BandwidthSeverity.NearLimit;
                statusText = "Near DP 1.4";
                explanationTitle = "Near DisplayPort 1.4 uncompressed limit";
                explanationBody =
                    $"At {totalGbps:F1} Gbps, this mode is close to DisplayPort 1.4's 25.9 Gbps usable capacity while still running uncompressed.";
            }
            else if (totalGbps <= 52.22)
            {
                severity = BandwidthSeverity.DscInfo;
                statusText = "DSC (DP 1.4)";
                dscWireGbps = totalGbps / 3.0;
                explanationTitle = "Display Stream Compression (DSC) on DP 1.4";
                explanationBody =
                    $"At {totalGbps:F1} Gbps uncompressed (~{dscWireGbps:F1} Gbps on wire with ~3:1 DSC), this exceeds DisplayPort 1.4's 25.9 Gbps uncompressed limit (though it fits uncompressed on DP 2.1 UHBR13.5).\n\n" +
                    "• DSC is a visually lossless compression standard built into high-refresh monitors\n" +
                    "• Completely normal over DisplayPort and rarely causes audio issues";
            }
            else
            {
                severity = BandwidthSeverity.DscRequired;
                statusText = "DSC Required";
                dscWireGbps = totalGbps / 3.0;
                explanationTitle = "Exceeds DP 2.1 UHBR13.5 (52.2 Gbps)";
                explanationBody =
                    $"At {totalGbps:F1} Gbps uncompressed (~{dscWireGbps:F1} Gbps on wire with ~3:1 DSC), Display Stream Compression is required to drive this mode.";
            }

            ticks =
            [
                new BandwidthTick(25.92, "25.9G (DP 1.4)", 25.92 / maxScale),
                new BandwidthTick(52.22, "52.2G (DP 2.1)", 52.22 / maxScale)
            ];

            zones =
            [
                new BandwidthTrackZone(0.0, Math.Min(1.0, 25.92 / maxScale), TrackZoneKind.Safe),
                new BandwidthTrackZone(Math.Min(1.0, 25.92 / maxScale), Math.Min(1.0, 52.22 / maxScale), TrackZoneKind.DscInfo),
                new BandwidthTrackZone(Math.Min(1.0, 52.22 / maxScale), 1.0, TrackZoneKind.Danger)
            ];
        }

        // Build per-segment signal anatomy objects
        double baseShare = totalGbps > 0 ? baseVideoGbps / totalGbps : 0;
        var baseSegment = new BandwidthSegment(
            "Base 8-bit",
            $"Base {baseVideoGbps:F1}G",
            baseVideoGbps,
            baseShare,
            $"Base 8-bit Active Video — {baseVideoGbps:F1} Gbps ({baseShare * 100:F0}%)",
            $"Raw active pixel payload for {width}×{height} at {refreshRateHz} Hz using 8-bit {formatLabel} ({baseBpc * channelsPerPixel:0.#} bits/pixel).\n\n" +
            "Lowering Refresh Rate directly shrinks this baseline segment proportionally.");

        BandwidthSegment? colorSegment = null;
        if (extraColorGbps > 0.01)
        {
            double colorShare = totalGbps > 0 ? extraColorGbps / totalGbps : 0;
            string extraLabel = $"+{effectiveBpc}-bit";
            string extraHint = effectiveBpc >= 12
                ? "12-bit adds twice as much extra color data as 10-bit while looking identical on consumer 10-bit OLED/TV panels. Dropping to 10-bit cuts this segment in half."
                : "10-bit adds 25% over 8-bit to eliminate dark-scene banding and match native 10-bit OLED/TV HDR panels.";

            colorSegment = new BandwidthSegment(
                extraLabel,
                $"{extraLabel} {extraColorGbps:F1}G",
                extraColorGbps,
                colorShare,
                $"Extra Color Depth ({effectiveBpc}-bit vs 8-bit) — +{extraColorGbps:F1} Gbps ({colorShare * 100:F0}%)",
                $"Additional {extraBpc} bits per channel above 8-bit across every pixel.\n\n{extraHint}");
        }

        double overheadShare = totalGbps > 0 ? overheadGbps / totalGbps : 0;
        string timingSource = isHardwareBlanking ? "measured live from display timing" : "estimated standard timing";
        string overheadDetails = connector == DisplayConnectorType.Hdmi
            ? $"Includes {blankingPct:F1}% blanking intervals ({timingSource}) plus 12.5% HDMI 2.1 FRL 16b/18b line coding.\n\n" +
              $"• Estimated pixel clock: {pixelClockMHz:F1} MHz\n" +
              "• HDMI audio packets (Dolby Atmos / eARC) ride inside these blanking intervals"
            : $"Includes {blankingPct:F1}% horizontal/vertical blanking intervals ({timingSource}).\n\n" +
              $"• Estimated pixel clock: {pixelClockMHz:F1} MHz\n" +
              "• DisplayPort 8b/10b / 128b/132b line coding is already accounted for in the 25.9G / 52.2G usable ceilings";

        var overheadSegment = new BandwidthSegment(
            "Overhead",
            $"Overhead {overheadGbps:F1}G",
            overheadGbps,
            overheadShare,
            $"Timing & Link Overhead — {overheadGbps:F1} Gbps ({overheadShare * 100:F0}%)",
            overheadDetails);

        // Enriched compact summary line: e.g. "4K · 120 Hz · 10-bit RGB Full · HDR"
        string resShort = FormatResolutionShort(width, height);
        string rangePart = !string.IsNullOrWhiteSpace(dynamicRange) ? $" {dynamicRange}" : string.Empty;
        string hdrPart = hdrEnabled.HasValue ? (hdrEnabled.Value ? " · HDR" : " · SDR") : string.Empty;
        string summary = $"{resShort} · {refreshRateHz} Hz · {effectiveBpc}-bit {formatLabel}{rangePart}{hdrPart}";

        double fillRatio = Math.Clamp(totalGbps / maxScale, 0.0, 1.0);

        return new BandwidthEstimate(
            totalGbps,
            maxScale,
            fillRatio,
            statusText,
            severity,
            summary,
            explanationTitle,
            explanationBody,
            dscWireGbps,
            pixelClockMHz,
            blankingPct,
            isHardwareBlanking,
            baseSegment,
            colorSegment,
            overheadSegment,
            zones,
            ticks);
    }

    public static string GetConnectorShortLabel(DisplayConnectorType connector) => connector switch
    {
        DisplayConnectorType.Hdmi => "HDMI",
        DisplayConnectorType.DisplayPort => "DP",
        DisplayConnectorType.Internal => "Internal",
        _ => ""
    };

    public static string NormalizeColorFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
            return "RGB";

        return format.Trim().ToUpperInvariant() switch
        {
            "RGB" => "RGB",
            "YUV444" or "YCBCR 4:4:4" or "YCBCR444" => "YCbCr 4:4:4",
            "YUV422" or "YCBCR 4:2:2" or "YCBCR422" => "YCbCr 4:2:2",
            "YUV420" or "YCBCR 4:2:0" or "YCBCR420" => "YCbCr 4:2:0",
            _ => "RGB"
        };
    }

    private static double GetChannelsPerPixel(string normalizedFormat) => normalizedFormat switch
    {
        "YCbCr 4:2:2" => 2.0,
        "YCbCr 4:2:0" => 1.5,
        _ => 3.0
    };

    private static string FormatResolutionShort(int width, int height)
    {
        if (width == 3840 && height == 2160) return "4K";
        if (width == 2560 && height == 1440) return "1440p";
        if (width == 1920 && height == 1080) return "1080p";
        if (width == 3440 && height == 1440) return "UWQHD";
        return $"{width}×{height}";
    }
}
