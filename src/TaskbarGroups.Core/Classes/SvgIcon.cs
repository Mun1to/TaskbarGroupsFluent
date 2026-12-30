#nullable enable

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;
using Svg;
using Svg.Skia;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Draws an .svg at the size it is needed (issue #51). Neither Windows nor WPF reads
    /// that format.
    /// The file is looked at first, see <see cref="SvgCheck"/>.
    /// </summary>
    public static class SvgIcon
    {
        // Far more than a drawing needs, and an end to one written to grow without limit.
        private const long LongestText = 32 * 1024 * 1024, LongestEntities = 4 * 1024 * 1024;

        static SvgIcon()
        {
            SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
            SvgDocument.ResolveExternalImages = ExternalType.None;
            SvgDocument.ResolveExternalElements = ExternalType.None;
        }

        public static bool Is(string? path)
            => string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The drawing with its longer side at <paramref name="side"/> pixels, or null if it
        /// cannot be read or there is nothing in it.
        /// </summary>
        public static Bitmap? Load(string path, int side)
        {
            try
            {
                using var stream = File.OpenRead(path);
                // Drawings made with Illustrator declare names of their own at the top and
                // use them below, so that part has to be read, but never from outside.
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Parse,
                    XmlResolver = null,
                    MaxCharactersInDocument = LongestText,
                    MaxCharactersFromEntities = LongestEntities
                });
                XElement? drawing = XDocument.Load(reader).Root;
                if (drawing is null) return null;
                SvgCheck.KeepInside(drawing);
                if (!SvgCheck.Ends(drawing)) return null;
                SvgCheck.GiveSize(drawing);

                using var svg = new SKSvg();
                using XmlReader checkedReader = drawing.CreateReader();
                SKPicture? picture = svg.Load(checkedReader);
                if (picture is null) return null;

                SKRect area = picture.CullRect;
                float longer = Math.Max(area.Width, area.Height);
                if (!(area.Width > 0 && area.Height > 0) || !float.IsFinite(longer)) return null;

                float scale = side / longer;
                var size = new SKImageInfo(Math.Max(1, (int)Math.Round(area.Width * scale)),
                    Math.Max(1, (int)Math.Round(area.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Unpremul);
                using var drawn = new SKBitmap(size.WithAlphaType(SKAlphaType.Premul));
                using (var canvas = new SKCanvas(drawn))
                {
                    canvas.Clear(SKColors.Transparent);
                    canvas.Scale(scale);
                    canvas.Translate(-area.Left, -area.Top);
                    canvas.DrawPicture(picture);
                }
                return ToBitmap(drawn, size);
            }
            catch { return null; }
        }

        private static Bitmap ToBitmap(SKBitmap drawn, SKImageInfo size)
        {
            var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, size.Width, size.Height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                using SKPixmap pixels = drawn.PeekPixels();
                pixels.ReadPixels(size, data.Scan0, data.Stride);
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }
    }
}
