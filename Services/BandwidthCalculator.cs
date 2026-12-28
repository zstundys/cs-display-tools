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

public sealed record BandwidthTick(double Gbps, string Label, double PositionRatio);

public sealed record BandwidthEstimate(
    double Gbps,
    double MaxScaleGbps,
    double FillRatio,
    string StatusText,
    BandwidthSeverity Severity,
    string SummaryText,
    string ExplanationTitle,
    string ExplanationBody,
    IReadOnlyList<BandwidthTick> Ticks);

public static class BandwidthCalculator
{
    public static BandwidthEstimate? Calculate(
        int width,
        int height,
        int refreshRateHz,
        int bitsPerChannel,
        string? colorFormat,
        DisplayConnectorType connector)
    {
        if (width <= 0 || height <= 0 || refreshRateHz <= 0)
            return null;

        int effectiveBpc = bitsPerChannel > 0 ? bitsPerChannel : 8;
        string formatLabel = NormalizeColorFormat(colorFormat);
        double channelsPerPixel = GetChannelsPerPixel(formatLabel);

        double gbps;
        double maxScale;
        BandwidthSeverity severity;
        string statusText;
        string explanationTitle;
        string explanationBody;
        List<BandwidthTick> ticks;

        if (connector == DisplayConnectorType.Hdmi)
        {
            // Estimate raw HDMI link rate (Gbps) so it maps directly to 18G / 40G / 48G port specs.
            // Standard CTA-861 TV timings use ~1.19x blanking up to 120Hz; >120Hz PC modes use tighter ~1.10x blanking.
            // HDMI 2.1 FRL uses 16b/18b line coding (1.125x overhead).
            double blankingFactor = refreshRateHz <= 120 ? 1.19 : 1.10;
            const double frlEncoding = 1.125;
            gbps = width * (double)height * refreshRateHz * (effectiveBpc * channelsPerPixel)
                   * blankingFactor * frlEncoding / 1_000_000_000.0;

            maxScale = Math.Max(54.0, Math.Ceiling((gbps + 4.0) / 4.0) * 4.0);

            if (gbps <= 36.0)
            {
                severity = BandwidthSeverity.Comfortable;
                statusText = "Comfortable";
                explanationTitle = "Comfortable HDMI headroom";
                explanationBody =
                    $"At {gbps:F1} Gbps, this mode fits well below both 40 Gbps and 48 Gbps HDMI 2.1 ceilings without compression.\n\n" +
                    "• Plenty of blanking-interval margin for Dolby Atmos / eARC audio packets\n" +
                    "• Lowest risk of intermittent audio crackles or signal dropouts";
            }
            else if (gbps <= 41.5)
            {
                severity = BandwidthSeverity.NearLimit;
                statusText = "Near 40G Limit";
                explanationTitle = "Near 40 Gbps HDMI 2.1 ceiling";
                explanationBody =
                    $"At {gbps:F1} Gbps, this mode sits right at the limit of 40 Gbps HDMI 2.1 TV ports (and uses most of a 48 Gbps port).\n\n" +
                    "• Usually stable on a certified Ultra High Speed (48 Gbps) cable\n" +
                    "• If you hear occasional Dolby Atmos dropouts, try dropping Color Depth (12-bit → 10-bit) or Refresh Rate";
            }
            else if (gbps <= 48.0)
            {
                severity = BandwidthSeverity.High;
                statusText = "40–48G (Tight)";
                explanationTitle = "Tight HDMI 2.1 bandwidth (40–48 Gbps)";
                explanationBody =
                    $"At {gbps:F1} Gbps, this exceeds 40 Gbps HDMI 2.1 TV ports (triggering DSC compression on those TVs) and runs close to the 48 Gbps maximum.\n\n" +
                    "• Tight blanking intervals and high link rates can cause intermittent Dolby Atmos / HDMI audio cutouts\n" +
                    "• Lowering Color Depth to 10-bit or Refresh Rate to 120 Hz (or lower) frees up significant headroom";
            }
            else
            {
                severity = BandwidthSeverity.DscRequired;
                statusText = "DSC Required";
                explanationTitle = "Exceeds uncompressed HDMI 2.1 (48 Gbps)";
                explanationBody =
                    $"At {gbps:F1} Gbps, this mode requires Display Stream Compression (DSC) even on full 48 Gbps HDMI 2.1 ports.\n\n" +
                    "• While DSC is visually lossless, high-refresh DSC modes over HDMI are the most common trigger for Dolby Atmos / eARC audio dropouts\n" +
                    "• Lowering Refresh Rate (e.g. 120 Hz) or Color Depth (10-bit) avoids DSC";
            }

            ticks =
            [
                new BandwidthTick(18.0, "18G", 18.0 / maxScale),
                new BandwidthTick(40.0, "40G", 40.0 / maxScale),
                new BandwidthTick(48.0, "48G", 48.0 / maxScale)
            ];
        }
        else
        {
            // DisplayPort / Internal: calculate net video payload rate (CVT-RBv2 ~1.06x blanking)
            // compared against DP 1.4 (25.92 Gbps usable) and DP 2.1 UHBR13.5 (52.22 Gbps usable).
            const double cvtRbFactor = 1.06;
            gbps = width * (double)height * refreshRateHz * (effectiveBpc * channelsPerPixel)
                   * cvtRbFactor / 1_000_000_000.0;

            maxScale = Math.Max(56.0, Math.Ceiling((gbps + 4.0) / 4.0) * 4.0);

            if (gbps <= 23.0)
            {
                severity = BandwidthSeverity.Comfortable;
                statusText = "Comfortable";
                explanationTitle = "Comfortable DisplayPort headroom";
                explanationBody =
                    $"At {gbps:F1} Gbps, this mode runs completely uncompressed with plenty of margin under DisplayPort 1.4's 25.9 Gbps usable payload limit.";
            }
            else if (gbps <= 25.92)
            {
                severity = BandwidthSeverity.NearLimit;
                statusText = "Near DP 1.4";
                explanationTitle = "Near DisplayPort 1.4 uncompressed limit";
                explanationBody =
                    $"At {gbps:F1} Gbps, this mode is close to DisplayPort 1.4's 25.9 Gbps usable capacity while still running uncompressed.";
            }
            else if (gbps <= 52.22)
            {
                severity = BandwidthSeverity.DscInfo;
                statusText = "DSC (DP 1.4)";
                explanationTitle = "Display Stream Compression (DSC) on DP 1.4";
                explanationBody =
                    $"At {gbps:F1} Gbps, this exceeds DisplayPort 1.4's 25.9 Gbps uncompressed limit (though it fits uncompressed on DP 2.1 UHBR13.5).\n\n" +
                    "• DSC is a visually lossless ~3:1 compression standard built into high-refresh monitors\n" +
                    "• Completely normal over DisplayPort and rarely causes audio issues";
            }
            else
            {
                severity = BandwidthSeverity.DscRequired;
                statusText = "DSC Required";
                explanationTitle = "Exceeds DP 2.1 UHBR13.5 (52.2 Gbps)";
                explanationBody =
                    $"At {gbps:F1} Gbps, Display Stream Compression (DSC) is required to drive this resolution, refresh rate, and color depth.";
            }

            ticks =
            [
                new BandwidthTick(25.92, "25.9G (DP 1.4)", 25.92 / maxScale),
                new BandwidthTick(52.22, "52.2G (DP 2.1)", 52.22 / maxScale)
            ];
        }

        double fillRatio = Math.Clamp(gbps / maxScale, 0.0, 1.0);
        string resShort = FormatResolutionShort(width, height);
        string summary = $"{resShort} · {refreshRateHz} Hz · {effectiveBpc}-bit {formatLabel}";

        return new BandwidthEstimate(
            gbps,
            maxScale,
            fillRatio,
            statusText,
            severity,
            summary,
            explanationTitle,
            explanationBody,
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
