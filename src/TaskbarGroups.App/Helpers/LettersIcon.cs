using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskbarGroups.Core;

namespace TaskbarGroups.App.Helpers;

/// <summary>An icon made of a few letters on a colour, with the round corners of Windows' own.</summary>
public static class LettersIcon
{
    public static BitmapSource Draw(string text, Color back, int size)
    {
        var visual = new DrawingVisual();
        using (DrawingContext to = visual.RenderOpen())
        {
            double corner = size * 0.22;
            to.DrawRoundedRectangle(new SolidColorBrush(back), null, new Rect(0, 0, size, size), corner, corner);

            text = text.Trim();
            if (text.Length > 0)
            {
                var written = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    100, Brushes.White, 1);
                Geometry letters = written.BuildGeometry(new Point(0, 0));
                Rect ink = letters.Bounds;
                if (!ink.IsEmpty && ink.Width > 0 && ink.Height > 0)
                {
                    // As big as fits, but one letter no bigger than two would be, and centred by its ink.
                    double scale = Math.Min(Math.Min(size * 0.78 / ink.Width, size * 0.62 / ink.Height), size * 0.62 / 100);
                    letters.Transform = new MatrixTransform(scale, 0, 0, scale,
                        size / 2.0 - (ink.X + ink.Width / 2) * scale, size / 2.0 - (ink.Y + ink.Height / 2) * scale);
                    to.DrawGeometry(InkOn(back), null, letters);
                }
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Letters this big read from a contrast of 3 up.
    private static Brush InkOn(Color back)
        => PanelLooks.WhiteOn(System.Drawing.Color.FromArgb(back.R, back.G, back.B)) >= 3
            ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));

    public static System.Drawing.Bitmap Make(string text, Color back, int size)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(Draw(text, back, size)));
        using var file = new MemoryStream();
        png.Save(file);
        using var read = System.Drawing.Image.FromStream(file);
        return new System.Drawing.Bitmap(read);
    }
}
