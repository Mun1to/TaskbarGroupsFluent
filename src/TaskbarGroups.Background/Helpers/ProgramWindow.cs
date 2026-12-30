using System;
using System.Runtime.InteropServices;
using System.Text;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background.Helpers;

/// <summary>What a preview needs of the window of another program. None of it waits for that program to answer.</summary>
internal static class ProgramWindow
{
    /// <summary>
    /// The programs that are open, and whether a window of theirs still is. Replaceable so
    /// a test can have some without a window of its own on anybody's taskbar.
    /// </summary>
    internal static Func<RunningPrograms> Running = RunningPrograms.Now;
    internal static Func<IntPtr, bool> IsThere = RunningPrograms.HasButton;

    public static string Title(IntPtr window)
    {
        var text = new StringBuilder(512);
        return InternalGetWindowText(window, text, text.Capacity) > 0 ? text.ToString() : string.Empty;
    }

    public static bool IsMinimized(IntPtr window) => IsIconic(window);

    /// <summary>Whether a picture of a minimized window is of the size it has when it is not, give or take its invisible edges.</summary>
    public static bool IsAsBigAs(IntPtr window, int width, int height)
    {
        var place = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        return GetWindowPlacement(window, ref place)
            && width >= place.Right - place.Left - 40 && height >= place.Bottom - place.Top - 40;
    }

    /// <summary>Restores it if it was minimized, and gives it the focus; or the dialog it is waiting on.</summary>
    public static void BringToFront(IntPtr window)
    {
        if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE);
        IntPtr dialog = GetLastActivePopup(window);
        SetForegroundWindow(dialog != IntPtr.Zero && IsWindowVisible(dialog) ? dialog : window);
    }

    /// <summary>
    /// Asks it to close, as its own X does: it can still ask what to do with what is not
    /// saved. False if Windows did not let it through, as with a program run as administrator.
    /// </summary>
    public static bool Close(IntPtr window) => PostMessageW(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length, Flags, ShowCommand, MinimizedX, MinimizedY, MaximizedX, MaximizedY, Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement place);

    private const int SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int how);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
}
