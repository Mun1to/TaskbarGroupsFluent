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

    /// <summary>
    /// Restores it if it was minimized, and gives it the focus; or the dialog it is waiting
    /// on. False if it is gone, or if Windows did not let it be restored, as with a program
    /// run as administrator.
    /// </summary>
    public static bool BringToFront(IntPtr window)
    {
        if (!IsWindow(window) || (IsIconic(window) && !ShowWindowAsync(window, SW_RESTORE))) return false;
        IntPtr dialog = GetLastActivePopup(window);
        if (dialog != IntPtr.Zero && IsWindowVisible(dialog)) window = dialog;
        if (!SetForegroundWindow(window)) Raise(window);
        return true;
    }

    // Windows can keep the focus where it is, and then at least the window is there to be
    // seen. Measured: of all the ways to ask for that, only this one is granted.
    private static void Raise(IntPtr window)
    {
        if ((GetWindowLongPtrW(window, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0) return; // it is always on top
        const uint how = SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS;
        SetWindowPos(window, HWND_TOPMOST, 0, 0, 0, 0, how);
        SetWindowPos(window, HWND_NOTOPMOST, 0, 0, 0, 0, how);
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
    private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_ASYNCWINDOWPOS = 0x4000;
    private const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 8;
    private static readonly IntPtr HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;
    private const uint WM_CLOSE = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int how);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint how);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
}
