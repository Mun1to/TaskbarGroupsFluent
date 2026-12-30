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
    /// The same, and comes back only once <paramref name="mark"/> is in the corner of the
    /// window. With every processor busy, what WPF had drawn was measured reaching the
    /// window some turns of the screen after <see cref="Finish(Dispatcher)"/> said, in 2 of
    /// every 48 showings. Telling it by what the window had before failed too: what is
    /// parked off every screen can come back blank, or half gone.
    /// </summary>
    /// <param name="mark">A colour from <see cref="NextMark"/>, drawn together with all the rest.</param>
    internal static void Finish(Dispatcher dispatcher, IntPtr hwnd, Color mark)
    {
        Finish(dispatcher);
        for (int turn = 0; turn < _mostTurns; turn++)
        {
            if (Corner(hwnd) == mark)
            {
                _mostTurns = MostTurns;
                return;
            }
            DwmFlush();
        }
        // It may be that it cannot be read here, and then every showing would wait for nothing.
        _mostTurns = FewTurns;
    }

    /// <summary>
    /// A colour no showing had just before, so close to <paramref name="like"/> that nobody
    /// would tell it apart, in a corner that Windows 11 does not even show.
    /// </summary>
    internal static Color NextMark(Color like)
    {
        _marks = (_marks + 1) & 0x1FF;
        return Color.FromRgb((byte)(like.R & ~7 | _marks & 7), (byte)(like.G & ~7 | _marks >> 3 & 7), (byte)(like.B & ~7 | _marks >> 6));
    }

    private static int _marks;

    // Half a second, which only a PC that cannot keep up gets to, and what it is when the mark never showed.
    private const int MostTurns = 30, FewTurns = 2;
    private static int _mostTurns = MostTurns;

    /// <summary>What Windows has in the first pixel of a window right now, seen or not.</summary>
    private static Color? Corner(IntPtr hwnd)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, 1, 1);
        IntPtr previous = SelectObject(dc, bitmap);
        try
        {
            if (!PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT)) return null;
            uint pixel = GetPixel(dc, 0, 0);
            return Color.FromRgb((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private const uint PW_RENDERFULLCONTENT = 2;

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr what);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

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
