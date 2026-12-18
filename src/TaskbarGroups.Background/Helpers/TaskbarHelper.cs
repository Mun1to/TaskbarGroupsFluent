using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// Locates the Windows taskbars and the cursor so the flyout can be positioned just
/// above the taskbar of the screen it was opened on, aligned to where the user clicked.
///
/// Everything here is in this process's own pixels, and so is everything else it
/// reads from Windows: the cursor, the windows, the screens. WPF runs it system DPI
/// aware, which means a screen at another scale reads as if it were at the system's,
/// so those pixels are not always real ones. They do all agree with each other. The
/// one thing that comes from outside is the watcher's rectangle, in real pixels, and
/// <see cref="FromRealPixels"/> brings it in.
/// </summary>
public static class TaskbarHelper
{
    public enum Edge { Left, Top, Right, Bottom }

    /// <summary>
    /// A taskbar, where it sits when it shows. One that hides itself may be out of sight
    /// or sliding at this moment, and Away is how far it is from that place.
    /// </summary>
    public struct TaskbarInfo
    {
        public int Left, Top, Right, Bottom;
        public int AwayX, AwayY;
        public Edge Edge;
        public IntPtr Handle;                  // zero if that screen has no taskbar
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;   // of the taskbar's screen
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTONULL = 0;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    /// <summary>The share of a taskbar that has to be on a screen for it to be that screen's.</summary>
    private const double OnScreenShare = 0.9;

    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    [DllImport("user32.dll")] private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);
    [DllImport("user32.dll")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string lpClassName, string? lpWindowName);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    /// <summary>
    /// The taskbar a panel opening at this point belongs to (issue #7). Each screen
    /// can have its own, and asking for Shell_TrayWnd alone only ever finds the one on
    /// the main screen.
    /// </summary>
    public static TaskbarInfo GetTaskbarAt(int x, int y)
    {
        var point = new POINT { X = x, Y = y };
        MONITORINFO screen = ScreenOf(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST));

        // The one under the point, which is the usual case.
        foreach (IntPtr bar in Taskbars())
        {
            if (GetWindowRect(bar, out RECT r) && Inside(r, point, 0))
                return Describe(bar, r, screen);
        }

        // Opened some other way, with the cursor up on the screen. Windows leaves a
        // taskbar behind for each screen that was unplugged, parked off screen and
        // still flagged visible, which this leaves out.
        foreach (IntPtr bar in Taskbars())
        {
            if (GetWindowRect(bar, out RECT r) && MostlyOn(r, screen.rcMonitor))
                return Describe(bar, r, screen);
        }

        // One that hides itself, out of sight or on its way. The panel goes where it
        // would with the taskbar showing: against the edge of the screen instead, it
        // ended up behind the taskbar once that came back (issue #37).
        foreach (IntPtr bar in Taskbars())
        {
            if (GetWindowRect(bar, out RECT r) && Peeks(ToRectangle(r), ToRectangle(screen.rcMonitor)))
                return Describe(bar, r, screen);
        }

        return WithoutTaskbar(screen);
    }

    /// <summary>
    /// True for a taskbar hidden past an edge of this screen, or partly: all along the
    /// edge, with no more than a couple of pixels left to bring it back by. One parked
    /// off every screen is nowhere near, and the neighbour's only touches a corner.
    /// </summary>
    internal static bool Peeks(System.Drawing.Rectangle bar, System.Drawing.Rectangle screen)
    {
        const int Sliver = 2;
        var near = System.Drawing.Rectangle.Inflate(screen, Sliver, Sliver);
        near.Intersect(bar);
        if (near.Width <= 0 || near.Height <= 0) return false;
        return bar.Width >= bar.Height ? near.Width >= bar.Width * OnScreenShare : near.Height >= bar.Height * OnScreenShare;
    }

    /// <summary>The taskbar's place when it shows: the same size, pushed inside its screen.</summary>
    internal static System.Drawing.Rectangle Shown(System.Drawing.Rectangle bar, System.Drawing.Rectangle screen)
    {
        if (bar.Width > screen.Width || bar.Height > screen.Height) return bar;
        bar.X = Math.Clamp(bar.X, screen.Left, screen.Right - bar.Width);
        bar.Y = Math.Clamp(bar.Y, screen.Top, screen.Bottom - bar.Height);
        return bar;
    }

    /// <summary>
    /// A button read while its taskbar was away from <paramref name="bar"/>, its place
    /// when it shows: the button is taken back with it. What matters of a button is where
    /// it is along the taskbar, so one caught halfway goes to the middle of it.
    /// </summary>
    internal static System.Drawing.Rectangle InPlace(System.Drawing.Rectangle button, System.Drawing.Rectangle bar, int awayX, int awayY)
    {
        if ((awayX == 0 && awayY == 0) || bar.Contains(TaskbarGroups.Core.TaskbarButtonCache.CenterOf(button))) return button;
        button.Offset(awayX, awayY);
        if (bar.Contains(TaskbarGroups.Core.TaskbarButtonCache.CenterOf(button))) return button;
        if (bar.Width >= bar.Height) button.Y = bar.Y + (bar.Height - button.Height) / 2;
        else button.X = bar.X + (bar.Width - button.Width) / 2;
        return button;
    }

    /// <summary>
    /// A screen with no taskbar of its own: the panel sits against the edge of the
    /// screen where the main taskbar is on its own.
    /// </summary>
    private static TaskbarInfo WithoutTaskbar(MONITORINFO screen)
    {
        Edge edge = Edge.Bottom;
        IntPtr main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero && GetWindowRect(main, out RECT r))
            edge = ResolveEdge(r, ScreenOf(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY)).rcMonitor);

        RECT work = screen.rcWork;
        RECT strip = edge switch
        {
            Edge.Top => new RECT { Left = work.Left, Top = work.Top, Right = work.Right, Bottom = work.Top },
            Edge.Left => new RECT { Left = work.Left, Top = work.Top, Right = work.Left, Bottom = work.Bottom },
            Edge.Right => new RECT { Left = work.Right, Top = work.Top, Right = work.Right, Bottom = work.Bottom },
            _ => new RECT { Left = work.Left, Top = work.Bottom, Right = work.Right, Bottom = work.Bottom },
        };
        TaskbarInfo info = Describe(IntPtr.Zero, strip, screen);
        info.Edge = edge;
        return info;
    }

    private static TaskbarInfo Describe(IntPtr bar, RECT now, MONITORINFO screen)
    {
        var at = bar == IntPtr.Zero ? ToRectangle(now) : Shown(ToRectangle(now), ToRectangle(screen.rcMonitor));
        var r = new RECT { Left = at.Left, Top = at.Top, Right = at.Right, Bottom = at.Bottom };
        var info = new TaskbarInfo
        {
            Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom,
            AwayX = r.Left - now.Left, AwayY = r.Top - now.Top,
            Edge = ResolveEdge(r, screen.rcMonitor),
            Handle = bar,
            WorkLeft = screen.rcWork.Left, WorkTop = screen.rcWork.Top,
            WorkRight = screen.rcWork.Right, WorkBottom = screen.rcWork.Bottom
        };
        if (bar == IntPtr.Zero) return info;

        // A taskbar that hides itself takes nothing from the work area, and the panel
        // has to stay clear of it all the same.
        switch (info.Edge)
        {
            case Edge.Top: info.WorkTop = Math.Max(info.WorkTop, r.Bottom); break;
            case Edge.Left: info.WorkLeft = Math.Max(info.WorkLeft, r.Right); break;
            case Edge.Right: info.WorkRight = Math.Min(info.WorkRight, r.Left); break;
            default: info.WorkBottom = Math.Min(info.WorkBottom, r.Top); break;
        }
        return info;
    }

    private static System.Drawing.Rectangle ToRectangle(RECT r)
        => System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    private static MONITORINFO ScreenOf(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info;
    }

    // Against the middle of its own screen: only the main screen starts at zero, and
    // one above it or to its left is all negative whichever edge the taskbar is on.
    private static Edge ResolveEdge(RECT bar, RECT screen)
    {
        if (bar.Right - bar.Left >= bar.Bottom - bar.Top)
            return bar.Top + bar.Bottom < screen.Top + screen.Bottom ? Edge.Top : Edge.Bottom;
        return bar.Left + bar.Right < screen.Left + screen.Right ? Edge.Left : Edge.Right;
    }

    private static bool MostlyOn(RECT bar, RECT screen)
    {
        long wide = Math.Min(bar.Right, screen.Right) - Math.Max(bar.Left, screen.Left);
        long high = Math.Min(bar.Bottom, screen.Bottom) - Math.Max(bar.Top, screen.Top);
        if (wide <= 0 || high <= 0) return false;
        long area = (long)(bar.Right - bar.Left) * (bar.Bottom - bar.Top);
        return wide * high >= area * OnScreenShare;
    }

    private static IEnumerable<IntPtr> Taskbars()
    {
        IntPtr main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero && IsWindowVisible(main)) yield return main;

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            if (IsWindowVisible(secondary)) yield return secondary;
        }
    }

    /// <summary>
    /// Brings a rectangle from real screen pixels into this process's own. The watcher
    /// reads the taskbar in real pixels, as it has to, and on a screen at another scale
    /// than the system's the two differ: taken as they came, the panel would open away
    /// from the icon and the icon would not count as part of the panel. The screen is
    /// the same to both, so the rectangle keeps its place within it. The middle of the
    /// rectangle decides the screen, as its far edge may already be on the next one.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) FromRealPixels(int left, int top, int right, int bottom)
    {
        var middle = new POINT { X = left + (right - left) / 2, Y = top + (bottom - top) / 2 };

        IntPtr monitor;
        MONITORINFO real;
        IntPtr previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            monitor = MonitorFromPoint(middle, MONITOR_DEFAULTTONEAREST);
            real = ScreenOf(monitor);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }

        RECT from = real.rcMonitor, to = ScreenOf(monitor).rcMonitor;
        if (from.Right <= from.Left || from.Bottom <= from.Top) return (left, top, right, bottom);

        double scaleX = (double)(to.Right - to.Left) / (from.Right - from.Left);
        double scaleY = (double)(to.Bottom - to.Top) / (from.Bottom - from.Top);
        return ((int)Math.Round(to.Left + (left - from.Left) * scaleX),
                (int)Math.Round(to.Top + (top - from.Top) * scaleY),
                (int)Math.Round(to.Left + (right - from.Left) * scaleX),
                (int)Math.Round(to.Top + (bottom - from.Top) * scaleY));
    }

    /// <summary>
    /// True if a rectangle in this process's own pixels, on the screen of a point in
    /// them, reaches another screen. Asked in real pixels: at another scale a screen
    /// reads narrower here than it really is, so a place that reads as empty can be
    /// right on top of it.
    /// </summary>
    public static bool ReachesAnotherScreen(int x, int y, int left, int top, int right, int bottom)
    {
        IntPtr own = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        RECT to = ScreenOf(own).rcMonitor;

        IntPtr previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            RECT from = ScreenOf(own).rcMonitor;
            if (to.Right <= to.Left || to.Bottom <= to.Top) return false;

            double scaleX = (double)(from.Right - from.Left) / (to.Right - to.Left);
            double scaleY = (double)(from.Bottom - from.Top) / (to.Bottom - to.Top);
            var real = new RECT
            {
                Left = (int)Math.Round(from.Left + (left - to.Left) * scaleX),
                Top = (int)Math.Round(from.Top + (top - to.Top) * scaleY),
                Right = (int)Math.Round(from.Left + (right - to.Left) * scaleX),
                Bottom = (int)Math.Round(from.Top + (bottom - to.Top) * scaleY)
            };
            IntPtr found = MonitorFromRect(ref real, MONITOR_DEFAULTTONULL);
            return found != IntPtr.Zero && found != own;
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>
    /// True if the cursor is anywhere on a taskbar. A hover-opened flyout checks
    /// this before showing, rather than checking the icon it came from: the icon's
    /// rectangle can be a moment out of date, and refusing to appear over a rounding
    /// error is worse than appearing once when the user has already moved along the
    /// taskbar. Leaving the taskbar altogether is the clear signal they are gone.
    /// </summary>
    public static bool CursorOnTaskbar(int margin = 0)
    {
        if (!GetCursorPos(out POINT p)) return true;

        foreach (IntPtr bar in Taskbars())
        {
            if (GetWindowRect(bar, out RECT r) && Inside(r, p, margin)) return true;
        }
        return false;
    }

    private static bool Inside(RECT r, POINT p, int margin)
        => p.X >= r.Left - margin && p.X < r.Right + margin
        && p.Y >= r.Top - margin && p.Y < r.Bottom + margin;

    // Read the actual button by group identity, independent of the pointer. A
    // shell without accessible buttons still gets the position saved at launch.
    private static int _readingClick;
    private static int _warmingCache;

    // Pinned shortcuts only change when the taskbar pin folder's stamp changes,
    // so clicks never pay to rescan shortcuts just because 30 seconds passed.
    private static readonly TaskbarGroups.Core.PinnedGroupsCache Pins = new(System.Threading.Timeout.InfiniteTimeSpan);
    private static readonly TaskbarGroups.Core.TaskbarButtonCache ButtonCache = new(TimeSpan.FromSeconds(2));

    /// <summary>
    /// Fast 0 ms check against cached button bounds in physical pixels. Succeeds
    /// only when <paramref name="launch"/> still sits on a cached button of
    /// <paramref name="group"/> on the same taskbar with unchanged pinned shortcuts,
    /// read in the last two seconds; sliding away along the taskbar or opening via
    /// Win+number misses and triggers a live UIA lookup.
    ///
    /// Only a fresh reading counts: on a centred taskbar every window that opens or
    /// closes slides the pinned buttons by half a button, which neither the bar's
    /// bounds nor the shortcuts show, and an older reading would put the panel
    /// between two icons. The live lookup at the point takes ~4 ms beside the layout.
    /// </summary>
    internal static bool TryCachedClickPosition(
        string group,
        System.Drawing.Point launch,
        out System.Drawing.Point position)
    {
        position = launch;

        IntPtr previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            TaskbarInfo bar = GetTaskbarAt(launch.X, launch.Y);
            if (bar.Handle == IntPtr.Zero) return false;
            var barRect = ToRectangle(bar);
            if (!barRect.Contains(launch)) return false;

            string stamp = TaskbarGroups.Core.PinnedGroups.Stamp();
            if (!ButtonCache.TryHit(bar.Handle, barRect, stamp, group, launch, out var center, out bool stale) || stale)
                return false;
            position = center;
            return true;
        }
        catch { return false; }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    internal static System.Threading.Tasks.Task<System.Drawing.Point>? FindClickPosition(string group, System.Drawing.Point launch)
    {
        // UI Automation runs off the window thread. Keep at most one click reader if
        // Explorer stops responding; a later click can still open immediately.
        if (System.Threading.Interlocked.Exchange(ref _readingClick, 1) != 0) return null;
        return System.Threading.Tasks.Task.Run(() =>
        {
            try { return ClickPosition(group, launch); }
            finally { System.Threading.Volatile.Write(ref _readingClick, 0); }
        });
    }

    /// <summary>
    /// Pre-warms UI Automation and populates the button cache for visible taskbars
    /// while a warm flyout is idle, keeping subsequent clicks off the UIA path.
    /// </summary>
    internal static void WarmButtonCacheAsync()
    {
        if (System.Threading.Interlocked.Exchange(ref _warmingCache, 1) != 0) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            IntPtr previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            try
            {
                string stamp = TaskbarGroups.Core.PinnedGroups.Stamp();
                var pins = Pins.Read();
                foreach (IntPtr bar in Taskbars())
                {
                    if (!GetWindowRect(bar, out RECT r)) continue;
                    var barRect = new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                    var buttons = ToCachedButtons(TaskbarGroups.Shell.TaskbarButtons.Read(bar, pins));
                    ButtonCache.Store(bar, barRect, stamp, buttons);
                }
            }
            catch { /* Explorer may be restarting while idle. */ }
            finally
            {
                SetThreadDpiAwarenessContext(previous);
                System.Threading.Volatile.Write(ref _warmingCache, 0);
            }
        });
    }

    private static System.Drawing.Point ClickPosition(string group, System.Drawing.Point launch)
    {
        IntPtr previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            TaskbarInfo bar = GetTaskbarAt(launch.X, launch.Y);
            if (bar.Handle == IntPtr.Zero) return launch;

            var barRect = ToRectangle(bar);
            string stamp = TaskbarGroups.Core.PinnedGroups.Stamp();
            var pins = Pins.Read();

            // 1. If the launch point is still on this taskbar, probe just that single
            //    point first (~4 ms) rather than walking the taskbar tree. If the user
            //    slid sideways onto empty taskbar space or another icon, this misses
            //    immediately and falls through to the group lookup below.
            if (barRect.Contains(launch)
                && TaskbarGroups.Shell.TaskbarButtons.TryReadAtPoint(bar.Handle, launch.X, launch.Y, pins, out string hitGroup, out var hitBox)
                && string.Equals(hitGroup, group, StringComparison.OrdinalIgnoreCase))
            {
                var hitRect = ToRectangle(hitBox);
                var center = TaskbarGroups.Core.TaskbarButtonCache.CenterOf(hitRect);
                if (barRect.Contains(center))
                {
                    ButtonCache.StoreGroup(bar.Handle, barRect, stamp, group, [hitRect]);
                    return center;
                }
            }

            // 2. Targeted lookup for the clicked group (filtered by candidate AppIds on
            //    Windows 11, falling back to a full read on Windows 10 or legacy IDs).
            //    When a group is pinned twice (an old pin beside a new one after a
            //    rename), pick the button nearest the launch point.
            var matches = TaskbarGroups.Shell.TaskbarButtons.FindGroup(bar.Handle, group, pins, out var allButtons);
            if (allButtons is not null)
                ButtonCache.Store(bar.Handle, barRect, stamp, ToCachedButtons(allButtons));

            if (matches.Count > 0)
            {
                var rects = new List<System.Drawing.Rectangle>(matches.Count);
                foreach (var box in matches) rects.Add(InPlace(ToRectangle(box), barRect, bar.AwayX, bar.AwayY));
                if (allButtons is null)
                    ButtonCache.StoreGroup(bar.Handle, barRect, stamp, group, rects);

                if (TaskbarGroups.Core.TaskbarButtonCache.NearestCenter(rects, barRect, launch) is { } found)
                    return found;
            }
        }
        catch (Exception) { /* Explorer may have restarted during the lookup. */ }
        finally { SetThreadDpiAwarenessContext(previous); }
        return launch;
    }

    private static System.Drawing.Rectangle ToRectangle(TaskbarInfo bar)
        => new(bar.Left, bar.Top, bar.Right - bar.Left, bar.Bottom - bar.Top);

    private static System.Drawing.Rectangle ToRectangle(System.Windows.Rect box)
    {
        int left = (int)Math.Round(box.Left);
        int top = (int)Math.Round(box.Top);
        int right = (int)Math.Round(box.Right);
        int bottom = (int)Math.Round(box.Bottom);
        return new System.Drawing.Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static List<(string Group, System.Drawing.Rectangle Bounds)> ToCachedButtons(
        IReadOnlyList<(string Group, System.Windows.Rect Bounds)> buttons)
    {
        var list = new List<(string Group, System.Drawing.Rectangle Bounds)>(buttons.Count);
        foreach (var (group, box) in buttons)
            list.Add((group, ToRectangle(box)));
        return list;
    }

    public static (int X, int Y) GetCursor()
    {
        GetCursorPos(out POINT p);
        return (p.X, p.Y);
    }
}
