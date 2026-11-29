#nullable enable annotations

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
    /// An environment variable on the process the icon by the clock starts, not a
    /// switch: a switch would stop the start from being a plain click, and with it the
    /// hand-off to the warm flyout that opens the panel in fifty milliseconds.
    /// </summary>
    public static class ClickSource
    {
        public const string TrayVariable = "TASKBARGROUPSFLUENT_CLICK_FROM_TRAY";

        public const string TrayValue = "1";

        /// <summary>True for the value the icon by the clock sets.</summary>
        public static bool IsTray(string? value) => value == TrayValue;
    }
}
