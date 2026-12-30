#nullable enable annotations

using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// A click on a group's button or on its icon by the clock, from the process it
    /// starts until a panel takes it.
    ///
    /// Two programs need this. The launcher is what a pinned group starts: a small
    /// native program that passes the click on to the panel already loaded, and starts
    /// the panel's own program when there is none (issue #37). The panel's program does
    /// the same for itself when it is started directly, as in a build without the
    /// launcher. This file and the ones it uses are compiled into both, so it must not
    /// reach for the settings, the groups or WPF: loading little is the launcher's point.
    /// </summary>
    public sealed class PanelClick
    {
        /// <summary>Marks the warm flyout's window so other processes can spot it.</summary>
        public const string WarmWindowTitle = "TaskbarGroupsFluent.WarmFlyout";

        /// <summary>Somewhere off every screen, where a warm flyout waits.</summary>
        public const int OffScreen = -32000;

        /// <summary>
        /// Anything left of this is the parking spot of a warm flyout. Far past any screen:
        /// the ones to the left of the main one are real places with negative coordinates,
        /// and a panel showing there must not read as parked.
        /// </summary>
        private const int Parked = OffScreen / 2;

        /// <summary>The click the launcher could not pass on, for the panel it starts.</summary>
        public const string RelayVariable = "TASKBARGROUPSFLUENT_CLICK";

        /// <summary>
        /// How long a click waits to reach the warm flyout. It answers at once unless
        /// it is in the middle of the request before this one, and then it is about to.
        /// </summary>
        private const int ReachMs = 2000;

        /// <summary>The group clicked.</summary>
        public string Group { get; private set; } = string.Empty;

        /// <summary>Where, in real pixels, when that is known.</summary>
        public Point? Origin { get; private set; }

        /// <summary>
        /// True when the group's icon by the clock was clicked: the panel then opens
        /// there, not over the group's pinned button (issue #36).
        /// </summary>
        public bool FromTray { get; private set; }

        /// <summary>
        /// The shortcut on the desktop that was opened, or null when the click came from
        /// somewhere else: the panel then opens beside its icon.
        /// </summary>
        public string? DesktopIcon { get; private set; }

        /// <summary>When Windows created the process the click started.</summary>
        public DateTime Started { get; private set; }

        /// <summary>The milliseconds from there to our first line, see <see cref="OpenTimes"/>.</summary>
        public double StartMs { get; private set; }

        /// <summary>
        /// Why this click was not served by a warm flyout, for <see cref="OpenTimes"/>:
        /// "no-panel" (none was loaded), "no-answer" (one was, and could not be
        /// reached), "panel-gone" (it went away while showing) or "panel-slow" (it was
        /// still there and had not shown when the patience ran out).
        /// </summary>
        public string Why { get; private set; } = "no-panel";

        /// <summary>The milliseconds since Windows created the process the click started.</summary>
        public double Age => (DateTime.UtcNow - Started).TotalMilliseconds;

        /// <summary>
        /// Only a click passes just the group name. The watcher, the right-click menu
        /// and the warm start all add a "--" switch and keep their own paths.
        /// </summary>
        public static bool IsPlain(string[] args)
        {
            if (args.Length == 0) return false;
            foreach (string a in args)
                if (a.StartsWith("--", StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>The click that started this process, or null if something else did.</summary>
        public static PanelClick? Read(string[] args)
        {
            // What Windows took to get us here, before any of our own work.
            DateTime started = OpenTimes.ProcessStart();
            double startMs = (DateTime.UtcNow - started).TotalMilliseconds;

            // Read once and cleared, so the apps opened from the panel do not inherit
            // it. The icon by the clock says where it is: the pointer can be far away by
            // now if the mouse moved sharply as it was clicked.
            string? tray = Take(ClickSource.TrayVariable);
            if (!IsPlain(args)) return null;

            bool fromTray = ClickSource.TryReadTray(tray, out var icon);
            return new PanelClick
            {
                // The pinned shortcut passes the name unquoted, so a name with spaces
                // arrives split across several args.
                Group = string.Join(" ", args),
                Origin = icon ?? WherePointed(),
                FromTray = fromTray,
                DesktopIcon = fromTray ? null : ClickSource.OnDesktop(OpenedThrough()),
                Started = started,
                StartMs = startMs
            };
        }

        /// <summary>
        /// What the panel's program needs to know of a click it was not started by: the
        /// launcher was, and what it read cannot be read again.
        /// </summary>
        public string ToRelay() => string.Join("|",
            Started.Ticks.ToString(CultureInfo.InvariantCulture),
            StartMs.ToString("0.###", CultureInfo.InvariantCulture),
            Origin is { } p ? FormattableString.Invariant($"{p.X},{p.Y}") : string.Empty,
            FromTray ? "tray" : DesktopIcon is { } icon ? DesktopMark + icon : string.Empty,
            Why);

        private const string DesktopMark = "desktop:";

        /// <summary>
        /// The click the launcher passes on to this process, or null if there is none.
        /// It was already offered to the warm flyout, so it only has to be shown.
        /// </summary>
        public static PanelClick? Relayed(string[] args) => FromRelay(args, Take(RelayVariable));

        public static PanelClick? FromRelay(string[] args, string? relay)
        {
            if (relay is null || !IsPlain(args)) return null;
            string[] parts = relay.Split('|');
            if (parts.Length != 5
                || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
                || ticks > DateTime.MaxValue.Ticks
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double startMs))
                return null;

            return new PanelClick
            {
                Group = string.Join(" ", args),
                Origin = ClickSource.TryReadTray(parts[2], out var at) ? at : null,
                FromTray = parts[3] == "tray",
                DesktopIcon = parts[3].StartsWith(DesktopMark, StringComparison.Ordinal) ? parts[3][DesktopMark.Length..] : null,
                Started = new DateTime(ticks, DateTimeKind.Utc),
                StartMs = startMs,
                Why = parts[4]
            };
        }

        /// <summary>
        /// Passes the click on to the warm flyout. Returns false whenever a panel has to
        /// be started for it instead: there is no warm flyout, or its panel never came up.
        /// </summary>
        public bool HandOff()
        {
            Why = "no-panel";
            if (!FlyoutChannel.IsFlyoutReady()) return false;

            IntPtr warm = FindWindow(null, WarmWindowTitle);
            if (warm == IntPtr.Zero) return false;

            // Windows let this process take the foreground, because the click that
            // started it was the user's. The panel lives in another process, so that
            // right is handed over; without it the panel would come up unable to take
            // the keyboard, and with it unable to close by losing it.
            GetWindowThreadProcessId(warm, out uint pid);
            if (pid != 0) AllowSetForegroundWindow(pid);

            bool wasOnScreen = OnScreen(warm);

            Why = "no-answer";
            if (!FlyoutChannel.Click(Group, Origin, FromTray, DesktopIcon, ReachMs)) return false;

            // Already showing a group (opened by hover): it takes the new one in place,
            // and there is nothing to wait for.
            if (wasOnScreen) return true;

            // Issue #20: waited for as long as it is still there. See HandOffWait.
            var clock = Stopwatch.StartNew();
            if (HandOffWait.ForPanel(() => OnScreen(warm), () => IsWindow(warm),
                    () => clock.ElapsedMilliseconds, () => Thread.Sleep(5)))
                return true;

            Why = IsWindow(warm) ? "panel-slow" : "panel-gone";
            return false;
        }

        /// <summary>
        /// Whether the panel can be seen: on a screen, and not cloaked by itself while
        /// it paints the group (issue #37). Cloaked by Windows is another matter, a
        /// virtual desktop it is not on, and waiting for that would never end.
        /// </summary>
        private static bool OnScreen(IntPtr hwnd)
            => GetWindowRect(hwnd, out RECT r) && r.Left > Parked && r.Top > Parked
            && (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0
                || (cloaked & DWM_CLOAKED_APP) == 0);

        private static string? Take(string variable)
        {
            string? value = Environment.GetEnvironmentVariable(variable);
            if (value is not null) Environment.SetEnvironmentVariable(variable, null);
            return value;
        }

        // Windows tells a program started through a shortcut which one it was, in place of
        // the title of a console. Measured: also through the alias of a Store package.
        private static string? OpenedThrough()
        {
            const uint TitleIsLinkName = 0x800;
            GetStartupInfo(out var startup);
            return (startup.Flags & TitleIsLinkName) != 0 ? Marshal.PtrToStringUni(startup.Title) : null;
        }

        // Explorer may supply the launch monitor in STARTUPINFO.hStdOutput. Keep a
        // physical point on that screen even if the pointer has already crossed away.
        private static Point? WherePointed()
        {
            IntPtr previous = SetThreadDpiAwarenessContext(PerMonitorV2);
            try
            {
                if (!GetCursorPos(out POINT point)) return null;
                GetStartupInfo(out var startup);
                var monitor = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
                // Only without STARTF_USESTDHANDLES (0x100) is hStdOutput the monitor.
                if ((startup.Flags & 0x100) == 0 && startup.StdOutput != IntPtr.Zero
                    && GetMonitorInfo(startup.StdOutput, ref monitor))
                {
                    point.X = Math.Clamp(point.X, monitor.Monitor.Left, monitor.Monitor.Right - 1);
                    point.Y = Math.Clamp(point.Y, monitor.Monitor.Top, monitor.Monitor.Bottom - 1);
                }
                return new Point(point.X, point.Y);
            }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        private static readonly IntPtr PerMonitorV2 = new(-4);
        private const int DWMWA_CLOAKED = 14;
        private const int DWM_CLOAKED_APP = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int Size;
            public RECT Monitor, Work;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct STARTUPINFO
        {
            public uint Size;
            public IntPtr Reserved, Desktop, Title;
            public uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public ushort Show, ReservedSize;
            public IntPtr ReservedData, StdInput, StdOutput, StdError;
        }

        [DllImport("kernel32.dll", EntryPoint = "GetStartupInfoW")]
        private static extern void GetStartupInfo(out STARTUPINFO startup);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
        private static extern IntPtr FindWindow(string? cls, string? title);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(uint pid);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
