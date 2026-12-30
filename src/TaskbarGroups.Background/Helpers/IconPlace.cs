using System;
using System.Drawing;

namespace TaskbarGroups.Background.Helpers;

/// <summary>Where the panel of a group opened from its icon on the desktop goes.</summary>
internal static class IconPlace
{
    /// <summary>
    /// Beside the icon, level with it: to the right, or to the left where the screen runs
    /// out. A panel too wide for either goes below it, or above. Always whole inside
    /// <paramref name="area"/>, and with the side of it the icon is on, which is where the
    /// panel comes in from.
    /// </summary>
    internal static (Point At, TaskbarHelper.Edge From) Beside(Rectangle icon, Size panel, Rectangle area, int gap)
    {
        area.Inflate(-gap, -gap);
        int right = icon.Right + gap, left = icon.Left - gap - panel.Width, below = icon.Bottom + gap;

        if (right + panel.Width <= area.Right) return (Inside(right, icon.Top), TaskbarHelper.Edge.Left);
        if (left >= area.Left) return (Inside(left, icon.Top), TaskbarHelper.Edge.Right);
        int middle = icon.Left + (icon.Width - panel.Width) / 2;
        return below + panel.Height <= area.Bottom
            ? (Inside(middle, below), TaskbarHelper.Edge.Top)
            : (Inside(middle, icon.Top - gap - panel.Height), TaskbarHelper.Edge.Bottom);

        Point Inside(int x, int y) => new(
            Math.Max(area.Left, Math.Min(x, area.Right - panel.Width)),
            Math.Max(area.Top, Math.Min(y, area.Bottom - panel.Height)));
    }
}
