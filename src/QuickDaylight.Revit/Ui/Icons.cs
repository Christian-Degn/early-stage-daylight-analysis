using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickDaylight.Revit.Ui;

/// <summary>Simple generated ribbon icons (rounded square with a short glyph), so no image files are needed.</summary>
internal static class Icons
{
    public static readonly Color Blue = Color.FromRgb(0x2F, 0x6D, 0xB5);
    public static readonly Color Green = Color.FromRgb(0x2E, 0x8B, 0x57);
    public static readonly Color Orange = Color.FromRgb(0xD9, 0x82, 0x1E);
    public static readonly Color Grey = Color.FromRgb(0x6B, 0x72, 0x80);

    public static ImageSource Create(string glyph, Color color, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var r = size * 0.18;
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(0.5, 0.5, size - 1, size - 1), r, r);
            var fontSize = size * (glyph.Length > 1 ? 0.42 : 0.6);
            var text = new FormattedText(
                glyph,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                fontSize,
                Brushes.White,
                1.0);
            dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        }

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }
}
