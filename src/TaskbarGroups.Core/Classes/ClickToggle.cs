using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Lets a second click on a group's taskbar button close its panel, as a second
    /// click on Start closes the Start menu (issue #17).
    ///
    /// Without it, that click did two things in a row: pressing the button took the
    /// focus from the panel, which closed it, and releasing it launched the group
    /// again, which opened it right back. So the panel notes here why it closed, and
    /// the click that follows asks before opening anything.
    ///
    /// In the registry, because the click arrives in a new process, and the panel it
    /// closed may already be gone. In a key Windows keeps in memory only, and never in a
    /// file: it was one, in the temp folder, and a click waited with no limit for as long
    /// as that file took to open. Four clicks in a row came up nine seconds later, all at
    /// once (issue #37). It holds one line, is read once per click and is gone when the
    /// user signs out.
    /// </summary>
    public static class ClickToggle
    {
        /// <summary>
        /// How long after the panel closed the launch still counts as the same click.
        /// Starting the process can take a while on a slow PC, and the cursor test
        /// below is what keeps a later click from being swallowed.
        /// </summary>
        private const int WindowMs = 3000;

        /// <summary>How far the cursor may be from where the panel closed, in pixels.</summary>
        private const int Slack = 30;

        /// <summary>
        /// Straight under Software, so nothing of it is left behind: a key that lives in
        /// memory only can sit in one that stays, but making that one would write to disk.
        /// With TBGF_CHANNEL set, as the tests do, one apart from the user's.
        /// </summary>
        private static string KeyPath
            => @"Software\TaskbarGroupsFluent.ClosedByClick" + Environment.GetEnvironmentVariable("TBGF_CHANNEL");

        /// <summary>
        /// Called by a panel that is closing because the user pressed the mouse on
        /// the taskbar. Notes the group and where the cursor is.
        /// </summary>
        public static void Remember(string group)
        {
            try
            {
                if (Cursor() is { } p) Remember(group, p.X, p.Y);
            }
            catch { /* without the note, the click just opens the panel again */ }
        }

        internal static void Remember(string group, int x, int y)
        {
            if (string.IsNullOrEmpty(group)) return;
            using var key = InMemory() ?? Registry.CurrentUser.CreateSubKey(KeyPath, true);
            key.SetValue(null, string.Join("|",
                DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture),
                x.ToString(CultureInfo.InvariantCulture),
                y.ToString(CultureInfo.InvariantCulture),
                group));
        }

        /// <summary>
        /// The key that goes with the session, or null where Windows will not have one: the
        /// Store version writes to a registry of its own. An ordinary key does there, and it
        /// does not wait for the disk either, as Windows writes it down later.
        /// </summary>
        private static RegistryKey InMemory()
        {
            try { return Registry.CurrentUser.CreateSubKey(KeyPath, true, RegistryOptions.Volatile); }
            catch { return null; }
        }

        /// <summary>
        /// Whether a click on <paramref name="group"/> is the one that just closed
        /// its panel, in which case nothing should open. The note is used up either
        /// way, so it can only ever swallow one click.
        /// </summary>
        public static bool JustClosed(string group)
            => JustClosed(group, Cursor);

        // In real pixels, whoever asks: the panel, that notes it, and the launcher, that
        // reads the note, are told different places on a screen with a scale of its own.
        private static (int X, int Y)? Cursor()
        {
            IntPtr previous = SetThreadDpiAwarenessContext(PerMonitorV2);
            try { return GetCursorPos(out POINT p) ? (p.X, p.Y) : null; }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        private static readonly IntPtr PerMonitorV2 = new(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        internal static bool JustClosed(string group, Func<(int X, int Y)?> cursor)
        {
            try
            {
                string note;
                using (var key = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                {
                    note = key?.GetValue(null) as string;
                    if (note is null) return false;
                    key.DeleteValue("", false);
                }
                string[] parts = note.Split(new[] { '|' }, 4);
                if (parts.Length != 4) return false;

                long ticks = long.Parse(parts[0], CultureInfo.InvariantCulture);
                int x = int.Parse(parts[1], CultureInfo.InvariantCulture);
                int y = int.Parse(parts[2], CultureInfo.InvariantCulture);

                double ago = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalMilliseconds;
                if (ago < 0 || ago > WindowMs) return false;
                if (!string.Equals(parts[3], group, StringComparison.OrdinalIgnoreCase)) return false;
                return cursor() is { } p && Math.Abs(p.X - x) <= Slack && Math.Abs(p.Y - y) <= Slack;
            }
            catch { return false; }
        }

        /// <summary>Whether the cursor is on a taskbar, the main one or another screen's.</summary>
        public static bool CursorOnTaskbar()
        {
            try
            {
                if (!GetCursorPos(out POINT p)) return false;
                IntPtr root = GetAncestor(WindowFromPoint(p), GA_ROOT);
                if (root == IntPtr.Zero) return false;
                var name = new System.Text.StringBuilder(64);
                GetClassName(root, name, name.Capacity);
                string cls = name.ToString();
                return cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        private const uint GA_ROOT = 2;

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT p);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
    }
}
