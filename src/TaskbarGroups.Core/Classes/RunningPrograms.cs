#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarGroups.Core
{
    /// <summary>What the windows of a program say of it, the way the taskbar tells them apart.</summary>
    public enum RunningState
    {
        /// <summary>It has none.</summary>
        Closed,

        /// <summary>It has some, all of them minimized.</summary>
        Minimized,

        /// <summary>At least one is on the screen.</summary>
        Open
    }

    /// <summary>
    /// The programs with a window on the taskbar right now, open or minimized, to tell
    /// which ones of a group are running (issue #37).
    ///
    /// It goes by the windows the taskbar itself would show and not by the list of
    /// processes: a program that only sits by the clock, or a browser that keeps a
    /// process going with no window left, is not one the user would call open.
    /// </summary>
    public sealed class RunningPrograms
    {
        /// <summary>A window's program: where it is on disk, and the id Windows groups it by, if it says one.</summary>
        internal readonly record struct Window(string Path, string AppId, bool Minimized = false, IntPtr Handle = default);

        private readonly List<Window> _windows;

        internal RunningPrograms(IEnumerable<Window> windows) => _windows = new List<Window>(windows);

        /// <summary>Looks at every window once. A few milliseconds, but never on the thread that draws.</summary>
        public static RunningPrograms Now()
        {
            var found = new List<Window>();
            var paths = new Dictionary<uint, (string Path, string AppId)>();
            EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!OnTheTaskbar(hwnd)) return true;
                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (!paths.TryGetValue(pid, out var process)) paths[pid] = process = ProcessOf(pid);
                    string id = AppIdOf(hwnd);
                    found.Add(new Window(process.Path, id.Length > 0 ? id : process.AppId, IsIconic(hwnd), hwnd));
                }
                catch { /* a window that went away while it was looked at */ }
                return true;
            }, IntPtr.Zero);
            return new RunningPrograms(found);
        }

        /// <summary>
        /// Whether <paramref name="entry"/> of a group is running, and how. Closed for what
        /// is not a program: a group, a separator, a folder, a document or a web address.
        /// It reads the entry's shortcut, so it can wait on the drive that is on.
        /// </summary>
        public RunningState Of(ProgramShortcut entry)
        {
            var windows = Matching(entry);
            if (windows.Count == 0) return RunningState.Closed;
            return windows.TrueForAll(w => w.Minimized) ? RunningState.Minimized : RunningState.Open;
        }

        /// <summary>
        /// The windows of <paramref name="entry"/>, the one used last first. None for what
        /// <see cref="Of"/> calls closed, and it can wait on a drive just the same.
        /// </summary>
        public IReadOnlyList<IntPtr> WindowsOf(ProgramShortcut entry) => Matching(entry).ConvertAll(w => w.Handle);

        /// <summary>
        /// The window to bring to the front instead of starting <paramref name="entry"/> once
        /// more: the one used last. Zero when it has to be started, either because it has none
        /// or because it asks its program for something of its own, as a shortcut to a page
        /// does of the browser and a folder to start in of a console: a window of that
        /// program may be showing anything else.
        /// </summary>
        public IntPtr WindowInsteadOf(ProgramShortcut entry)
        {
            if (entry == null || !string.IsNullOrWhiteSpace(entry.Arguments) || !string.IsNullOrWhiteSpace(entry.StartIn)) return IntPtr.Zero;
            var windows = Matching(entry, asItIs: true);
            return windows.Count > 0 ? windows[0].Handle : IntPtr.Zero;
        }

        // Asked for as it is, a shortcut that passes arguments on is not its program.
        private List<Window> Matching(ProgramShortcut entry, bool asItIs = false)
        {
            if (entry == null || _windows.Count == 0 || entry.IsSeparator || entry.IsGroup) return new();
            try
            {
                string? app = entry.isWindowsApp ? entry.FilePath : ShellFolder.AppIdOf(entry.ShellItem);
                if (app is not null)
                {
                    var windows = Match(ProgramOf(string.Empty, app), app);
                    if (windows.Count > 0) return windows;
                    // A desktop app from the list is known there by an id of its own,
                    // which its windows often don't carry: then its program tells.
                    return Known(AppCatalog.DesktopLaunchPath(app), asItIs);
                }
                return Known(entry.IsShellItem ? ShellFolder.PathOf(entry.ShellItem) : entry.FilePath, asItIs);
            }
            catch { return new(); }
        }

        private List<Window> Known(string? path, bool asItIs)
        {
            if (string.IsNullOrWhiteSpace(path)) return new();
            path = Environment.ExpandEnvironmentVariables(path);
            string kind = Path.GetExtension(path);
            if (kind.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return Match(path, string.Empty);
            if (!kind.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return new();

            ShellLink.ReadShortcut(path, out string target, out string arguments, out string appId);
            // Those of a web app only name it, and so does its id.
            if (asItIs && !string.IsNullOrWhiteSpace(arguments) && !IsWebApp(appId)) return new();
            return Match(ProgramOf(Environment.ExpandEnvironmentVariables(target ?? string.Empty), appId ?? string.Empty), appId ?? string.Empty);
        }

        // File Explorer's own shortcut names no program, only its id.
        private static string ProgramOf(string target, string appId)
            => target.Length == 0 && string.Equals(appId, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") : target;

        /// <summary>
        /// The taskbar's own rule: with an id on both sides the id decides, so that a web
        /// app is not taken for the browser it runs in; if not, the program on disk does.
        /// </summary>
        private List<Window> Match(string path, string appId) => _windows.FindAll(w => IsOf(w, path, appId));

        private static bool IsOf(Window window, string path, string appId)
        {
            if (appId.Length > 0 && window.AppId.Length > 0)
                return string.Equals(appId, window.AppId, StringComparison.OrdinalIgnoreCase);

            bool program = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            // Without an id to go by, a window that says it is a web app is not the browser's own.
            return program && !IsWebApp(window.AppId)
                && string.Equals(path, window.Path, StringComparison.OrdinalIgnoreCase);
        }

        // The id Chrome, Edge and the browsers made from them give to the web apps they install.
        private static bool IsWebApp(string? appId) => appId?.Contains("._crx_", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>Whether a window is still there for the user, with a button on the taskbar.</summary>
        public static bool HasButton(IntPtr window) => OnTheTaskbar(window);

        // The windows the taskbar gives a button to, by the rules Windows documents.
        private static bool OnTheTaskbar(IntPtr hwnd)
        {
            if (!IsWindowVisible(hwnd)) return false;
            long style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
            if ((style & WS_EX_APPWINDOW) == 0
                && ((style & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)) return false;
            // Visible in name only: a Store app put to sleep, or a window on another desktop.
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
            return GetWindowTextLengthW(hwnd) > 0;
        }

        private static (string Path, string AppId) ProcessOf(uint pid)
        {
            IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return (string.Empty, string.Empty);
            try
            {
                var text = new StringBuilder(1024);
                int length = text.Capacity;
                string path = QueryFullProcessImageNameW(process, 0, text, ref length) ? text.ToString() : string.Empty;
                text.Clear();
                length = text.Capacity;
                string id = GetApplicationUserModelId(process, ref length, text) == 0 ? text.ToString() : string.Empty;
                return (path, id);
            }
            finally { CloseHandle(process); }
        }

        private static string AppIdOf(IntPtr hwnd)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out IPropertyStore? store) != 0 || store is null) return string.Empty;
            try
            {
                PropertyKey key = AppUserModelId;
                if (store.GetValue(ref key, out PropVariant value) != 0) return string.Empty;
                try { return value.Type == VT_LPWSTR ? Marshal.PtrToStringUni(value.Pointer) ?? string.Empty : string.Empty; }
                finally { PropVariantClear(ref value); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        private const int GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14;
        private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;
        private const uint GW_OWNER = 4, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const ushort VT_LPWSTR = 31;

        private static readonly PropertyKey AppUserModelId = new()
        { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey { public Guid Format; public uint Id; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr Pointer, More; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        private delegate bool EnumProc(IntPtr hwnd, IntPtr state);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc each, IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint which);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);
        [DllImport("shell32.dll")]
        private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore? store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    }
}
