using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// Lets a warm flyout paint a new group before anyone sees it (issue #37).
///
/// WPF draws nothing in a window that is off every screen, so a flyout parked
/// there cannot get the next group ready: however long it waited, it came in
/// wearing the icons of the group before and swapped them in front of the user
/// (measured: in 7 of every 8 showings, for up to 65 ms). It has to be on a screen
/// to be painted, so it goes to its place cloaked, which is Windows' own way of
/// keeping a window on screen and composed without showing it, and is uncloaked
/// once the new group is in it.
/// </summary>
internal static class UnseenPaint
{
    private const int DWMWA_CLOAK = 13;

    /// <summary>
    /// Hides a window, or shows it again, without moving it or taking its focus
    /// away. False if Windows turned it down, and then it shows as it always did.
    /// Replaceable so a test can watch it without a panel on anybody's screen.
    /// </summary>
    internal static Func<IntPtr, bool, bool> Cloak = (hwnd, on) =>
    {
        int value = on ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
    };

    /// <summary>
    /// The same, for a window that was showing something else: comes back once that is no
    /// longer in it. With every processor busy, what WPF had drawn was measured reaching
    /// the window a turn or two of the screen after <see cref="Finish(Dispatcher)"/> said,
    /// in 2 of every 48 showings, so the window itself is asked.
    /// </summary>
    /// <param name="before">What it had, from <see cref="Look"/>; null if it cannot be told apart.</param>
    internal static void Finish(Dispatcher dispatcher, IntPtr hwnd, Picture? before)
    {
        Finish(dispatcher);
        if (before is null || before.IsBlank) return;
        for (int turn = 0; turn < MostTurns && Look(hwnd)?.LooksLike(before) == true; turn++) DwmFlush();
    }

    /// <summary>About a tenth of a second: two groups that look the same must not hold the panel for longer.</summary>
    private const int MostTurns = 6;

    /// <summary>What Windows has in a window right now, seen or not. Null if it cannot be read.</summary>
    internal static Picture? Look(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out RECT r)) return null;
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        if (width <= 0 || height <= 0) return null;

        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        IntPtr previous = SelectObject(dc, bitmap);
        try
        {
            if (!PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT)) return null;
            SelectObject(dc, previous);
            var pixels = new uint[width * height];
            var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
            return GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0 ? null : new Picture(width, height, pixels);
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    internal sealed class Picture(int width, int height, uint[] pixels)
    {
        // The grain of the glass, and what is behind it, are not something drawn in it.
        private const int Different = 40, Enough = 20;

        /// <summary>Whether there is nothing drawn in it: a panel that left by fading out, for one.</summary>
        public bool IsBlank
        {
            get
            {
                uint first = pixels[height / 2 * width + 4];
                int drawn = 0;
                for (int i = 0; i < pixels.Length; i += 3)
                    if (Far(pixels[i], first) && ++drawn > Enough) return false;
                return true;
            }
        }

        /// <summary>Whether the two show the same, where they overlap: one may be of another size.</summary>
        public bool LooksLike(Picture other)
        {
            int across = Math.Min(width, other.Width), down = Math.Min(height, other.Height), apart = 0;
            for (int y = 0; y < down; y += 2)
                for (int x = 0; x < across; x += 2)
                    if (Far(pixels[y * width + x], other.At(x, y)) && ++apart > Enough) return false;
            return true;
        }

        private int Width => width;
        private int Height => height;
        private uint At(int x, int y) => pixels[y * width + x];

        private static bool Far(uint a, uint b)
            => Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) > Different
            || Math.Abs((int)(a >> 8 & 0xFF) - (int)(b >> 8 & 0xFF)) > Different
            || Math.Abs((int)(a >> 16 & 0xFF) - (int)(b >> 16 & 0xFF)) > Different;
    }

    private const uint PW_RENDERFULLCONTENT = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int DotsX, DotsY;
        public uint Colours, ColoursThatMatter;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr what);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint first, uint lines, [Out] uint[] pixels, ref BitmapHeader header, uint usage);

    /// <summary>
    /// Draws what is still waiting to be drawn and comes back once it is in the
    /// window, not just handed over: WPF draws on a thread of its own, some frames
    /// later, and nothing public says when it is done.
    /// </summary>
    internal static void Finish(Dispatcher dispatcher)
    {
        // Loaded comes right after the drawing in the queue, so by then it was sent.
        dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        try
        {
            if (Context is not null && Complete is not null)
            {
                Complete.Invoke(Context.Invoke(null, new object[] { dispatcher }), null);
                // Drawn is not yet in the window: Windows puts it there at its next turn of
                // the screen. On a busy PC that was measured up to 27 ms later, with the
                // panel already in sight wearing the icons of the group before.
                DwmFlush();
                return;
            }
        }
        catch { /* the long way round, below */ }

        // A couple of turns of the screen, which is what it takes when all is well.
        DwmFlush();
        DwmFlush();
    }

    // What WPF itself calls when a window is resized, to never show the old content
    // at the new size. Two screen refreshes instead were measured letting the old
    // icons through in 3 showings of 8.
    private static readonly Type? MediaContext = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");

    private static readonly MethodInfo? Context = MediaContext?.GetMethod("From",
        BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, new[] { typeof(Dispatcher) });

    private static readonly MethodInfo? Complete = MediaContext?.GetMethod("CompleteRender",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);

    /// <summary>Whether this version of WPF can say when it is done drawing.</summary>
    internal static bool CanTell => Context is not null && Complete is not null;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
