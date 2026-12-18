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
