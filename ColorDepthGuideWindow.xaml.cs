using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;

namespace DisplayRefreshRate;

public partial class ColorDepthGuideWindow : FluentWindow
{
    public ColorDepthGuideWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RenderGradientExamples();
    }

    private void RenderGradientExamples()
    {
        // Generate crisp visual examples showing a dark-blue HDR-like gradient ramp:
        // 8-bit exaggerates dark-scene quantization into visible contour bands so the effect
        // is immediately clear on any monitor; 10-bit and 12-bit both render glass-smooth
        // to demonstrate why 12-bit looks visually identical on consumer 10-bit panels.
        Gradient8BitImage.Source = CreateGradientBitmap(width: 520, height: 36, quantizedSteps: 14);
        Gradient10BitImage.Source = CreateGradientBitmap(width: 520, height: 36, quantizedSteps: 0);
        Gradient12BitImage.Source = CreateGradientBitmap(width: 520, height: 36, quantizedSteps: 0);
    }

    private static WriteableBitmap CreateGradientBitmap(int width, int height, int quantizedSteps)
    {
        var bmp = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        int stride = width * 4;
        byte[] pixels = new byte[height * stride];

        // Deep night-sky gradient (where banding is most visible in real HDR movies & games)
        // Left: near-black navy (#050914) -> Mid: deep cobalt (#163A70) -> Right: soft sky blue (#4B8FD9)
        var rng = new Random(42);

        for (int x = 0; x < width; x++)
        {
            double t = x / (double)(width - 1);

            if (quantizedSteps > 0)
            {
                t = Math.Floor(t * quantizedSteps) / (quantizedSteps - 1);
                t = Math.Clamp(t, 0.0, 1.0);
            }

            // Smooth non-linear ramp emphasizing dark shadow tones
            double r = Lerp3(5.0, 22.0, 75.0, t);
            double g = Lerp3(9.0, 58.0, 143.0, t);
            double b = Lerp3(20.0, 112.0, 217.0, t);

            for (int y = 0; y < height; y++)
            {
                double dither = quantizedSteps > 0 ? 0.0 : (rng.NextDouble() - 0.5) * 0.75;
                byte rb = (byte)Math.Clamp(Math.Round(r + dither), 0, 255);
                byte gb = (byte)Math.Clamp(Math.Round(g + dither), 0, 255);
                byte bb = (byte)Math.Clamp(Math.Round(b + dither), 0, 255);

                int idx = y * stride + x * 4;
                pixels[idx + 0] = bb;
                pixels[idx + 1] = gb;
                pixels[idx + 2] = rb;
                pixels[idx + 3] = 255;
            }
        }

        bmp.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        bmp.Freeze();
        return bmp;
    }

    private static double Lerp3(double c0, double c1, double c2, double t)
    {
        if (t <= 0.5)
        {
            double u = t * 2.0;
            return c0 + (c1 - c0) * u;
        }
        else
        {
            double u = (t - 0.5) * 2.0;
            return c1 + (c2 - c1) * u;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
