#nullable enable annotations

using System;
using System.Drawing;
using System.Globalization;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Tells a click on a group's icon by the clock from a click on its pinned button
    /// (issue #36).
    ///
    /// A click on the pinned button is followed to that button, so the panel sits over
    /// it even if the pointer slid along the taskbar while it opened (#35). A click by
    /// the clock must not be: that group can be pinned on the taskbar too, and looking
    /// for its button put the panel over the pinned one, far from the icon clicked.
    ///
    /// The icon by the clock also says where it is, in real pixels, when it can: the
    /// pointer read by the panel's own process can be far away by then, if the mouse
    /// moved sharply as it was clicked.
    ///
    /// An environment variable on the process the icon by the clock starts, not a
    /// switch: a switch would stop the start from being a plain click, and with it the
    /// hand-off to the warm flyout that opens the panel in fifty milliseconds.
    /// </summary>
    public static class ClickSource
    {
        public const string TrayVariable = "TASKBARGROUPSFLUENT_CLICK_FROM_TRAY";

        /// <summary>The value when the icon could not tell where it is.</summary>
        public const string TrayValue = "1";

        /// <summary>The value the icon by the clock sets: where it is, or just that it was it.</summary>
        public static string TrayValueAt(Point? at)
            => at is { } p ? p.X.ToString(CultureInfo.InvariantCulture) + "," + p.Y.ToString(CultureInfo.InvariantCulture) : TrayValue;

        /// <summary>True for a value the icon by the clock sets.</summary>
        public static bool IsTray(string? value) => TryReadTray(value, out _);

        /// <summary>
        /// Reads what the icon by the clock set: true if it was the icon, with where it
        /// is when it said so.
        /// </summary>
        public static bool TryReadTray(string? value, out Point? at)
        {
            at = null;
            if (value == TrayValue) return true;
            if (value is null) return false;

            string[] parts = value.Split(',');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x)
                || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int y))
                return false;
            at = new Point(x, y);
            return true;
        }
    }
}
