using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// Where an icon is on the desktop, asked of the Explorer that shows it. By its file and
/// not by the pointer, so it is right too when it was opened with the keyboard.
///
/// Not through UI Automation, as the buttons of the taskbar are: measured on a desktop of
/// fifty icons, it says there are none. This way it takes some sixty milliseconds.
/// </summary>
internal static class DesktopIcons
{
    private static int _asking;

    /// <summary>What is asked. The tests have an answer of their own.</summary>
    internal static Func<string, Rectangle?> Ask { get; set; } = AskExplorer;

    /// <summary>
    /// The place of the icon of <paramref name="link"/>, with its name, in real pixels, or
    /// null if it is not to be found. One question at a time: with an Explorer that no
    /// longer answers, the next click opens all the same.
    /// </summary>
    internal static Task<Rectangle?>? Find(string link)
    {
        if (Interlocked.Exchange(ref _asking, 1) != 0) return null;
        return Task.Run(() =>
        {
            try { return Ask(link); }
            catch { return null; }
            finally { Volatile.Write(ref _asking, 0); }
        });
    }

    internal static Rectangle? AskExplorer(string link)
    {
        var held = new List<object>();
        T Hold<T>(object it) { held.Add(it); return (T)it; }
        IntPtr previous = SetThreadDpiAwarenessContext(PerMonitorV2), item = IntPtr.Zero;
        try
        {
            object desktop = 0, nothing = null!;
            var windows = Hold<IShellWindows>(new ShellWindows());
            var services = Hold<IServiceProvider>(windows.FindWindowSW(ref desktop, ref nothing, SWC_DESKTOP, out int hwnd, SWFO_NEEDDISPATCH));
            Guid top = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), browserId = typeof(IShellBrowser).GUID;
            var view = Hold<IFolderView>(Hold<IShellBrowser>(services.QueryService(ref top, ref browserId)).QueryActiveShellView());

            IntPtr list = FindWindowEx(FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null), IntPtr.Zero, "SysListView32", null);
            if (list == IntPtr.Zero || SHParseDisplayName(link, IntPtr.Zero, out item, 0, out _) != 0) return null;

            POINT at = view.GetItemPosition(ILFindLastID(item)), cell = view.GetSpacing();
            int size = 48;
            try { ((IFolderView2)view).GetViewModeAndIconSize(out _, out size); }
            catch { /* the size icons have unless told otherwise */ }
            return ClientToScreen(list, ref at)
                ? Cell(new Point(at.X, at.Y), new Size(cell.X, cell.Y), (int)(size * GetDpiForWindow(list) / 96))
                : null;
        }
        finally
        {
            if (item != IntPtr.Zero) Marshal.FreeCoTaskMem(item);
            foreach (object it in held) Marshal.ReleaseComObject(it);
            SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>
    /// What an icon takes up with its name below, as wide as its column: Windows gives
    /// the corner of the picture, which is in the middle of it.
    /// </summary>
    internal static Rectangle Cell(Point picture, Size cell, int size)
        => cell.Width < size || cell.Height < size
            ? new Rectangle(picture, new Size(size, size))
            : new Rectangle(picture.X - (cell.Width - size) / 2, picture.Y, cell.Width, cell.Height);

    private static readonly IntPtr PerMonitorV2 = new(-4);
    private const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows { }

    // Only what is called has its real shape; the rest is there to keep the order.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        void Count(); void Item(); void NewEnum(); void Register(); void RegisterPending(); void Revoke(); void OnNavigate(); void OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW(ref object place, ref object root, int kind, out int hwnd, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryService(ref Guid service, ref Guid id);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void SetStatusText();
        void EnableModeless(); void TranslateAccelerator(); void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryActiveShellView();
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder(); void Item(); void ItemCount(); void Items();
        void GetSelectionMarkedItem(); void GetFocusedItem();
        POINT GetItemPosition(IntPtr item);
        POINT GetSpacing();
    }

    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder(); void Item(); void ItemCount(); void Items();
        void GetSelectionMarkedItem(); void GetFocusedItem(); void GetItemPosition(); void GetSpacing(); void GetDefaultSpacing();
        void GetAutoArrange(); void SelectItem(); void SelectAndPositionItems();
        void SetGroupBy(); void GetGroupBy(); void SetViewProperty(); void GetViewProperty(); void SetTileViewProperties();
        void SetExtendedTileViewProperties(); void SetText(); void SetCurrentFolderFlags(); void GetCurrentFolderFlags();
        void GetSortColumnCount(); void SetSortColumns(); void GetSortColumns(); void GetItem(); void GetVisibleItem();
        void GetSelectedItem(); void GetSelection(); void GetSelectionState(); void InvokeVerbOnSelection(); void SetViewModeAndIconSize();
        void GetViewModeAndIconSize(out int mode, out int size);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint ask, out uint said);

    [DllImport("shell32.dll")] private static extern IntPtr ILFindLastID(IntPtr item);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(nint parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
