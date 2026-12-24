using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using TaskbarGroups.Core;

namespace TaskbarGroups.Hover;

/// <summary>
/// Tells which group the cursor rests on by looking at the taskbar, for taskbars
/// that will not say it any other way (issue #12).
///
/// Start11 draws a taskbar of its own over the one of Windows 11 ("SDTaskbar"),
/// and it offers nothing to read: no buttons through UI Automation, no tooltip
/// while the cursor rests (both measured on ProNotion's PC). The Windows 11
/// taskbar is still there underneath, with its buttons squeezed to a few pixels
/// each, so reading it pointed at the wrong icon. What Start11 does show is the
/// icon itself, and the icon of a group is ours: we drew it. So the pixels around
/// the cursor are compared with each pinned group's icon, at the sizes a taskbar
/// draws icons, and the group whose icon is clearly there is the one under it.
///
/// It only ever runs when the cursor has come to rest on such a taskbar, and it
/// reads a small square of the screen around the cursor, in memory, nothing more.
/// </summary>
internal static class IconMatcher
{
    /// <summary>
    /// How different the screen may be from a group's icon and still be that icon,
    /// as <see cref="Score"/> counts it. Measured on a real Windows 11 taskbar with
    /// six groups and seven other apps: the groups scored 4.9 to 10.1, and no other
    /// app came under 27.4. On taskbars drawn in memory the way another program
    /// might, at 16 to 30 pixels: the groups came out at up to 13.7, one drawn in
    /// thin lines up to 27 at the smallest sizes, and another app's icon passed for
    /// that one at 22.7. Kept well under that: a group missed now and then costs a
    /// click, one opened that was not meant costs more.
    /// </summary>
    internal const double Threshold = 16;

    /// <summary>
    /// How closely the drawing itself has to follow the icon's, from 0 (nothing in
    /// common) to 1 (the same), as <see cref="Compare"/> counts it. The mean
    /// difference alone cannot tell apart two icons that are mostly one colour: a
    /// group without an icon of its own gets its initial on a blue square, and "D"
    /// came within 9.5 of "1" (issue #45), so while the group under the cursor was
    /// not known, the other one opened. Measured on that taskbar: the wrong
    /// group reached 0.54 at most and the right one 0.93 to 0.97; on another, of
    /// Windows 11, the right ones went from 0.97 to 0.99.
    /// </summary>
    internal const double MinLikeness = 0.75;

    /// <summary>An icon with less detail than this, in levels out of 255, is one flat colour: only its colour can be told.</summary>
    private const double FlatDetail = 6;

    /// <summary>
    /// How many of an icon's pixels the first pass over the taskbar goes by, at
    /// least. Going by all of them takes a tenth of a second at 200% scale.
    /// </summary>
    private const int CoarseSample = 150;

    /// <summary>How many places the first pass leaves for the second to look at closely.</summary>
    private const int CoarseSpots = 4;

    /// <summary>
    /// The darkest a taskbar's icons may be drawn and still be read, as a share of
    /// their own brightness. An open panel lays its shadow over the taskbar, and on
    /// the one of issue #46 the icons under it came down to 0.8: none of them was
    /// recognised, so going from one group to the next showed nothing.
    /// </summary>
    private const double DarkestShade = 0.6;

    /// <summary>
    /// A pixel of the icon is compared when it is at least this opaque, and taken
    /// as background when it is less than <see cref="Clear"/>.
    /// </summary>
    private const int Covered = 64, Clear = 8;

    /// <summary>
    /// The group whose icon is under <paramref name="cursor"/> on the taskbar
    /// <paramref name="bar"/>, with the rectangle of its icon and of the row of
    /// the taskbar it sits in, or null when no group's icon is clearly there.
    /// <paramref name="dpi"/> is the taskbar's, and tells how many rows it holds.
    /// </summary>
    public static (string Group, RECT Icon, RECT Row)? GroupAt(POINT cursor, RECT bar, IReadOnlyList<PinnedGroup> pins, int dpi = 96)
        => GroupAt(cursor, bar, pins, dpi, out _);

    /// <summary>As above, and with every group's best score, for tests and reports.</summary>
    public static (string Group, RECT Icon, RECT Row)? GroupAt(POINT cursor, RECT bar, IReadOnlyList<PinnedGroup> pins,
        int dpi, out List<(string Group, double Score, double Likeness, RECT Icon)> scores)
    {
        scores = new();
        if (pins.Count == 0) return null;

        // The older taskbar, as StartAllBack brings it back, can be stretched to two
        // or three rows of icons (mihha's, issue #12: 86 pixels high, two rows of 43
        // with 32 pixel icons). Its icons then sit in the middle of their row, not of
        // the bar, so they are looked for in the row the cursor is in. If none is
        // found there the bar is tried as a single row after all, which is what a
        // tall bar of big icons is.
        int rows = Rows(bar, dpi);
        if (rows > 1)
        {
            RECT row = RowAt(cursor, bar, rows);
            var found = Look(cursor, row, pins, scores, maxShare: 0.80, reachShare: 0.70);
            if (found is not null) return found;
            scores = new();
        }
        return Look(cursor, bar, pins, scores, maxShare: 0.70, reachShare: 0.50);
    }

    /// <summary>
    /// How many rows of icons a taskbar this thick holds. A row of the older taskbar
    /// is 40 pixels at 100% scale, 30 with small icons; the one of Windows 11 is 48.
    /// Only a taskbar along the top or bottom is ever stretched to several rows.
    /// </summary>
    internal static int Rows(RECT bar, int dpi)
    {
        if (bar.Width < bar.Height) return 1;
        double row = 40.0 * Math.Max(96, dpi) / 96.0;
        return Math.Clamp((int)Math.Round(bar.Height / row), 1, 4);
    }

    /// <summary>The row of <paramref name="bar"/>, out of <paramref name="rows"/>, that the cursor is in.</summary>
    internal static RECT RowAt(POINT cursor, RECT bar, int rows)
    {
        int thick = bar.Height;
        int index = Math.Clamp((cursor.Y - bar.Top) * rows / Math.Max(1, thick), 0, rows - 1);
        return new RECT
        {
            Left = bar.Left, Right = bar.Right,
            Top = bar.Top + thick * index / rows,
            Bottom = bar.Top + thick * (index + 1) / rows
        };
    }

    /// <summary>
    /// The search itself, in <paramref name="bar"/>, which is a whole taskbar or one
    /// row of it. An icon can take up to <paramref name="maxShare"/> of its
    /// thickness, and the cursor can be up to <paramref name="reachShare"/> of it
    /// away from the icon's centre: half a button where buttons are square, as on
    /// Windows 11, and more on the older taskbar, whose buttons are wider than high.
    /// </summary>
    private static (string Group, RECT Icon, RECT Row)? Look(POINT cursor, RECT bar, IReadOnlyList<PinnedGroup> pins,
        List<(string Group, double Score, double Likeness, RECT Icon)> scores, double maxShare, double reachShare)
    {
        bool across = bar.Width >= bar.Height;          // a taskbar along the top or bottom
        int thick = across ? bar.Height : bar.Width;
        if (thick < 16) return null;

        // Where the icon's centre can be: within about a button of the cursor along
        // the bar, and close to the middle of the bar across it.
        int along = (int)Math.Round(thick * 0.75);
        int acrossSlack = Math.Max(2, (int)Math.Round(thick * 0.15));
        int maxSize = (int)Math.Round(thick * maxShare);
        int pad = maxSize / 2 + 2;

        Rectangle area = across
            ? Rectangle.FromLTRB(cursor.X - along - pad, (bar.Top + bar.Bottom) / 2 - acrossSlack - pad,
                                 cursor.X + along + pad, (bar.Top + bar.Bottom) / 2 + acrossSlack + pad)
            : Rectangle.FromLTRB((bar.Left + bar.Right) / 2 - acrossSlack - pad, cursor.Y - along - pad,
                                 (bar.Left + bar.Right) / 2 + acrossSlack + pad, cursor.Y + along + pad);
        area.Intersect(Rectangle.FromLTRB(bar.Left, bar.Top, bar.Right, bar.Bottom));
        if (area.Width <= 0 || area.Height <= 0) return null;

        Screen screen;
        try { screen = Screen.Grab(area); }
        catch { return null; }

        foreach (var pin in pins)
        {
            Find best = Nothing;
            foreach (int size in Sizes(thick, maxShare))
            foreach (var template in Template.For(pin.GroupName, size))
            {
                Find here = Search(screen, template, across, cursor, bar, along, acrossSlack);
                if (here.IsBetterThan(best)) best = here;
            }
            if (best == Nothing) continue;

            // A thick taskbar is not tried at every size, and thin lines do not line up
            // in one that is a pixel off: the ones in between are tried in that place.
            RECT found = best.Icon;
            for (int size = found.Width - SizeStep(thick) + 1; size < found.Width + SizeStep(thick); size++)
            {
                if (size == found.Width) continue;
                foreach (var template in Template.For(pin.GroupName, size))
                {
                    Find here = Settle(screen, template, (found.Left + found.Right - size) / 2, (found.Top + found.Bottom - size) / 2);
                    if (here.IsBetterThan(best)) best = here;
                }
            }
            scores.Add((pin.GroupName, best.Score, best.Likeness, best.Icon));
        }

        scores.Sort((a, b) => a.Score.CompareTo(b.Score));

        // The search reaches past the button under the cursor, so a neighbouring
        // group's icon can be found too: of the icons that are clearly there, the
        // one meant is the one the cursor is on, which is the nearest. Two found in
        // the same place are the same icon used by two groups, and the closer
        // likeness wins.
        (string Group, double Score, double Likeness, RECT Icon)? pick = null;
        double pickDistance = double.MaxValue;
        foreach (var s in scores)
        {
            if (s.Score > Threshold || s.Likeness < MinLikeness) continue;
            double centre = across ? (s.Icon.Left + s.Icon.Right) / 2.0 : (s.Icon.Top + s.Icon.Bottom) / 2.0;
            double distance = Math.Abs(centre - (across ? cursor.X : cursor.Y));
            if (distance > thick * reachShare) continue;
            if (distance < pickDistance - 3) { pick = s; pickDistance = distance; }
        }
        return pick is { } p ? (p.Group, p.Icon, bar) : null;
    }

    /// <summary>The icon sizes worth trying on a taskbar, or a row of one, this thick.</summary>
    private static IEnumerable<int> Sizes(int thick, double maxShare)
    {
        for (int s = (int)Math.Round(thick * 0.30); s <= (int)Math.Round(thick * maxShare); s += SizeStep(thick))
            yield return s;
    }

    private static int SizeStep(int thick) => Math.Max(1, thick / 24);

    /// <summary>
    /// The best place for <paramref name="t"/> in the search range: a coarse pass
    /// every two pixels, going by a sample of the icon, then every pixel around the
    /// best few of it with the whole icon. It goes by the drawing and not by the
    /// colours: in a shadow, a dark icon is no further from an empty stretch of the
    /// taskbar than from itself a pixel off its place.
    /// </summary>
    private static Find Search(Screen screen, Template t, bool across,
        POINT cursor, RECT bar, int along, int acrossSlack)
    {
        int midAcross = across ? (bar.Top + bar.Bottom) / 2 : (bar.Left + bar.Right) / 2;
        int centreAlong = across ? cursor.X : cursor.Y;
        int half = t.Size / 2;

        // Best first, and no two of them side by side: those are the same place.
        Span<(double Fit, int A, int B)> spots = stackalloc (double, int, int)[CoarseSpots];
        spots.Fill((double.MinValue, 0, 0));
        int step = Math.Max(1, t.Count / CoarseSample);
        for (int a = centreAlong - along; a <= centreAlong + along; a += 2)
            for (int b = midAcross - acrossSlack; b <= midAcross + acrossSlack; b += 2)
            {
                double fit = Fit(screen, t, X(a, b), Y(a, b), step);
                if (fit > spots[^1].Fit) Keep(spots, (fit, a, b));
            }

        Find best = Nothing;
        foreach (var spot in spots)
        {
            if (spot.Fit == double.MinValue) break;
            Find here = Settle(screen, t, X(spot.A, spot.B), Y(spot.A, spot.B));
            if (here.IsBetterThan(best)) best = here;
        }
        return best;

        int X(int a, int b) => (across ? a : b) - half;
        int Y(int a, int b) => (across ? b : a) - half;

        static void Keep(Span<(double Fit, int A, int B)> spots, (double Fit, int A, int B) spot)
        {
            int slot = spots.Length - 1;
            for (int i = 0; i < spots.Length; i++)
            {
                if (spots[i].Fit == double.MinValue || Math.Abs(spots[i].A - spot.A) > 2 || Math.Abs(spots[i].B - spot.B) > 2) continue;
                if (spots[i].Fit >= spot.Fit) return;
                slot = i;
                break;
            }
            for (; slot > 0 && spots[slot - 1].Fit < spot.Fit; slot--) spots[slot] = spots[slot - 1];
            spots[slot] = spot;
        }
    }

    /// <summary>The very place of <paramref name="t"/>, a pixel at most from (<paramref name="left"/>, <paramref name="top"/>).</summary>
    private static Find Settle(Screen screen, Template t, int left, int top)
    {
        double fit = double.MinValue;
        int x = 0, y = 0;
        for (int i = left - 1; i <= left + 1; i++)
            for (int j = top - 1; j <= top + 1; j++)
            {
                double here = Fit(screen, t, i, j, 1);
                if (here > fit) { fit = here; x = i; y = j; }
            }
        if (fit == double.MinValue) return Nothing;

        var (likeness, shade) = Compare(screen, t, x, y, 1);
        return new Find(Score(screen, t, x, y, shade), likeness ?? 1, new RECT { Left = x, Top = y, Right = x + t.Size, Bottom = y + t.Size });
    }

    /// <summary>
    /// How good a place looks while searching, more being better: by its drawing, or
    /// by its colour when the icon has none to go by.
    /// </summary>
    private static double Fit(Screen screen, Template t, int left, int top, int step)
    {
        if (!Inside(screen, t, left, top)) return double.MinValue;
        var (likeness, shade) = Compare(screen, t, left, top, step);
        return likeness ?? 1 - Score(screen, t, left, top, shade) / (2 * Threshold);
    }

    private static bool Inside(Screen screen, Template t, int left, int top)
        => left >= screen.Left && top >= screen.Top
        && left + t.Size <= screen.Left + screen.Width && top + t.Size <= screen.Top + screen.Height;

    /// <summary>A place on the taskbar an icon was looked for in, with what was found there.</summary>
    private readonly record struct Find(double Score, double Likeness, RECT Icon)
    {
        /// <summary>
        /// One that follows the drawing comes before any that only has the colour: a
        /// small copy of an icon fits in the plain part of a big one.
        /// </summary>
        public bool IsBetterThan(Find other)
        {
            bool drawn = Likeness >= MinLikeness;
            return drawn == other.Likeness >= MinLikeness ? Score < other.Score : drawn;
        }
    }

    private static readonly Find Nothing = new(double.MaxValue, 0, default);

    /// <summary>
    /// How unlike the icon the screen is with the icon's top-left corner at
    /// (<paramref name="left"/>, <paramref name="top"/>), in screen pixels: the mean
    /// difference per colour channel, out of 255. A taskbar blends the edges of an
    /// icon, and all of an icon drawn in thin lines, with whatever is behind it, so
    /// the icon is laid over the background seen around it in the same spot (a
    /// highlight, a translucent bar) and compared as the taskbar would show it,
    /// each pixel counting as much as it is opaque, and in the <paramref name="shade"/> it is in.
    /// </summary>
    private static double Score(Screen screen, Template t, int left, int top, double shade)
    {
        int x0 = left - screen.Left, y0 = top - screen.Top;
        var (br, bg, bb) = Background(screen, t, x0, y0);

        double sum = 0;
        for (int i = 0; i < t.Count; i++)
        {
            int px = screen.Pixels[(y0 + t.Y[i]) * screen.Width + x0 + t.X[i]];
            double a = t.A[i], rest = 1 - a, lit = a * shade;
            sum += a * (Math.Abs(((px >> 16) & 0xFF) - (lit * t.R[i] + rest * br))
                      + Math.Abs(((px >> 8) & 0xFF) - (lit * t.G[i] + rest * bg))
                      + Math.Abs((px & 0xFF) - (lit * t.B[i] + rest * bb)));
        }
        return sum / (t.Weight * 3.0);
    }

    /// <summary>The colour behind the icon, from the pixels it leaves clear.</summary>
    private static (double R, double G, double B) Background(Screen screen, Template t, int x0, int y0)
    {
        double br = 0, bg = 0, bb = 0;
        int nb = t.BackX.Length;
        for (int i = 0; i < nb; i++)
        {
            int px = screen.Pixels[(y0 + t.BackY[i]) * screen.Width + x0 + t.BackX[i]];
            br += (px >> 16) & 0xFF; bg += (px >> 8) & 0xFF; bb += px & 0xFF;
        }
        return nb > 0 ? (br / nb, bg / nb, bb / nb) : (0, 0, 0);
    }

    /// <summary>
    /// How closely the drawing on screen follows the icon's, and how bright it is.
    ///
    /// The likeness is the correlation between the two, whatever the shade or the
    /// tint they are in, over the icon and the background it leaves clear; null for an
    /// icon too flat here to have a drawing. The shade is 1 for an icon as it is and
    /// less under a shadow: the share of its own colours that comes closest to what is
    /// on screen. An icon with no drawing is only taken as it is. Only one of every <paramref name="step"/> pixels is looked at.
    /// </summary>
    private static (double? Likeness, double Shade) Compare(Screen screen, Template t, int left, int top, int step)
    {
        int x0 = left - screen.Left, y0 = top - screen.Top;
        var (br, bg, bb) = Background(screen, t, x0, y0);

        // The icon as the taskbar would show it is shade * own + back, one part from
        // the icon and one from what is behind it, and the shade is only known at the
        // end: so the sums of each part are kept apart.
        double ownR = 0, ownG = 0, ownB = 0, backR = 0, backG = 0, backB = 0, seenR = 0, seenG = 0, seenB = 0;
        double ownOwn = 0, ownBack = 0, backBack = 0, ownSeen = 0, backSeen = 0, seenSeen = 0;
        int n = 0, all = t.Count + t.BackX.Length;
        for (int i = 0; i < all; i += step)
        {
            int x, y;
            double a = 0, r = 0, g = 0, b = 0;
            if (i < t.Count)
            {
                x = t.X[i]; y = t.Y[i]; a = t.A[i];
                r = a * t.R[i]; g = a * t.G[i]; b = a * t.B[i];
            }
            else { x = t.BackX[i - t.Count]; y = t.BackY[i - t.Count]; }
            double kr = (1 - a) * br, kg = (1 - a) * bg, kb = (1 - a) * bb;

            int px = screen.Pixels[(y0 + y) * screen.Width + x0 + x];
            double sr = (px >> 16) & 0xFF, sg = (px >> 8) & 0xFF, sb = px & 0xFF;
            ownR += r; ownG += g; ownB += b;
            backR += kr; backG += kg; backB += kb;
            seenR += sr; seenG += sg; seenB += sb;
            ownOwn += r * r + g * g + b * b;
            ownBack += r * kr + g * kg + b * kb;
            backBack += kr * kr + kg * kg + kb * kb;
            ownSeen += r * sr + g * sg + b * sb;
            backSeen += kr * sr + kg * sg + kb * sb;
            seenSeen += sr * sr + sg * sg + sb * sb;
            n++;
        }

        double shade = ownOwn <= 0 ? 1 : Math.Clamp((ownSeen - ownBack) / ownOwn, DarkestShade, 1);

        double iconVar = shade * shade * (ownOwn - (ownR * ownR + ownG * ownG + ownB * ownB) / n)
            + 2 * shade * (ownBack - (ownR * backR + ownG * backG + ownB * backB) / n)
            + backBack - (backR * backR + backG * backG + backB * backB) / n;
        double seenVar = seenSeen - (seenR * seenR + seenG * seenG + seenB * seenB) / n;
        double shared = shade * (ownSeen - (ownR * seenR + ownG * seenG + ownB * seenB) / n)
            + backSeen - (backR * seenR + backG * seenG + backB * seenB) / n;

        // With no drawing to go by, a shade would let any darker patch pass for it.
        if (iconVar / (3 * n) < FlatDetail * FlatDetail) return (null, 1);
        return (seenVar <= 0 ? 0 : shared / Math.Sqrt(iconVar * seenVar), shade);
    }

    /// <summary>
    /// For tests only: hands over a picture of the given area instead of reading the
    /// screen, so a taskbar drawn in memory can stand in for one on screen.
    /// </summary>
    internal static Func<Rectangle, Bitmap>? PictureForTests { get; set; }

    /// <summary>A copy of a piece of the screen, as 0xAARRGGBB values.</summary>
    private sealed class Screen
    {
        public int Left, Top, Width, Height;
        public int[] Pixels = Array.Empty<int>();

        public static Screen Grab(Rectangle area)
        {
            using var bmp = PictureForTests?.Invoke(area) ?? new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            if (PictureForTests is null)
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size, CopyPixelOperation.SourceCopy);
            var data = bmp.LockBits(new Rectangle(0, 0, area.Width, area.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[area.Width * area.Height];
                for (int y = 0; y < area.Height; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * area.Width, area.Width);
                return new Screen { Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height, Pixels = pixels };
            }
            finally { bmp.UnlockBits(data); }
        }
    }

    /// <summary>
    /// A group's icon at one size: the pixels it covers, with how opaque each is,
    /// and a sample of the ones it leaves clear, where the background shows. Built
    /// once per group and size, and again if the icon file changes.
    /// </summary>
    private sealed class Template
    {
        public int Size, Count;
        public double Weight;
        public int[] X = Array.Empty<int>(), Y = Array.Empty<int>();
        public int[] R = Array.Empty<int>(), G = Array.Empty<int>(), B = Array.Empty<int>();
        public double[] A = Array.Empty<double>();
        public int[] BackX = Array.Empty<int>(), BackY = Array.Empty<int>();

        private static readonly Dictionary<(string, int), (DateTime Written, List<Template> T)> Cache = new();

        /// <summary>
        /// The group's icon at <paramref name="size"/>, drawn the ways a taskbar may
        /// draw it: from the picture in the icon file nearest that size, or shrunk
        /// from a bigger one. A taskbar's choice shows most in icons made of thin
        /// lines, which come out quite different either way.
        /// </summary>
        public static List<Template> For(string group, int size)
        {
            string path = Path.Combine(Paths.ConfigPath, group, "GroupIcon.ico");
            DateTime written;
            try { written = File.GetLastWriteTimeUtc(path); }
            catch { return new(); }

            if (Cache.TryGetValue((group, size), out var hit) && hit.Written == written) return hit.T;
            var list = new List<Template>();
            foreach (int from in new[] { size, 32, 48 })
            {
                if (from < size && from != size) continue;
                // An icon file with a single picture gives the same one every time.
                try { if (Build(path, size, from) is { } t && !list.Exists(t.IsSameAs)) list.Add(t); } catch { }
            }
            Cache[(group, size)] = (written, list);
            return list;
        }

        private bool IsSameAs(Template other)
            => Count == other.Count && X.AsSpan().SequenceEqual(other.X) && Y.AsSpan().SequenceEqual(other.Y)
            && R.AsSpan().SequenceEqual(other.R) && G.AsSpan().SequenceEqual(other.G) && B.AsSpan().SequenceEqual(other.B)
            && A.AsSpan().SequenceEqual(other.A);

        private static Template? Build(string path, int size, int from)
        {
            if (!File.Exists(path)) return null;
            using var icon = new Icon(path, from, from);
            using var raw = icon.ToBitmap();
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(raw, 0, 0, size, size);
            }

            var xs = new List<int>(); var ys = new List<int>();
            var rs = new List<int>(); var gs = new List<int>(); var bs = new List<int>();
            var alphas = new List<double>();
            var backX = new List<int>(); var backY = new List<int>();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.A < Covered)
                    {
                        if (c.A < Clear) { backX.Add(x); backY.Add(y); }
                        continue;
                    }
                    xs.Add(x); ys.Add(y); rs.Add(c.R); gs.Add(c.G); bs.Add(c.B); alphas.Add(c.A / 255.0);
                }

            // An icon that covers too little of its square leaves too little to tell it by.
            double weight = alphas.Sum();
            if (weight < size * size / 10.0) return null;

            // A few dozen background pixels are plenty to tell its colour.
            int step = Math.Max(1, backX.Count / 48);
            return new Template
            {
                Size = size, Count = xs.Count, Weight = weight,
                X = xs.ToArray(), Y = ys.ToArray(), R = rs.ToArray(), G = gs.ToArray(), B = bs.ToArray(),
                A = alphas.ToArray(),
                BackX = backX.Where((_, i) => i % step == 0).ToArray(),
                BackY = backY.Where((_, i) => i % step == 0).ToArray()
            };
        }
    }
}
