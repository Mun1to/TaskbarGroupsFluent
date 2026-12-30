using System;
using System.Collections.Generic;
using System.Linq;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// Where the preview of an app's windows goes: next to its panel, on the side where it
/// covers nothing. A low panel gets it over the app, as the taskbar would, and a tall
/// one beside it, or it would be too far from the app to go to. All in screen pixels.
/// </summary>
internal static class PreviewPlace
{
    internal readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool Contains(int x, int y, int margin = 0)
            => x >= Left - margin && x < Right + margin && y >= Top - margin && y < Bottom + margin;
        public bool Meets(Box other)
            => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
    }

    private enum Side { Over, Under, Right, Left }

    /// <summary>
    /// Whether it goes beside the panel, and then its windows go one under another, to
    /// stay close to the app; if not, one next to another.
    /// </summary>
    public static bool IsBeside(Box panel, TaskbarHelper.Edge taskbar)
        => taskbar is TaskbarHelper.Edge.Left or TaskbarHelper.Edge.Right || panel.Height > panel.Width;

    /// <param name="panel">The panel the app is in.</param>
    /// <param name="app">Its button.</param>
    /// <param name="others">The other panels on screen, not to be covered.</param>
    /// <param name="screen">The room there is, without the taskbar.</param>
    public static (int X, int Y) Of(Box panel, Box app, int width, int height, IReadOnlyCollection<Box> others,
        Box screen, TaskbarHelper.Edge taskbar, int gap)
    {
        Side away = taskbar == TaskbarHelper.Edge.Top ? Side.Under : Side.Over;
        Side[] sides = taskbar switch
        {
            TaskbarHelper.Edge.Left => [Side.Right, Side.Over, Side.Under],
            TaskbarHelper.Edge.Right => [Side.Left, Side.Over, Side.Under],
            _ when IsBeside(panel, taskbar) => [Side.Right, Side.Left, away],
            _ => [away, Side.Right, Side.Left],
        };

        // No nearer the taskbar than the panel itself, which keeps clear of one that hides.
        int top = screen.Top + gap, bottom = screen.Bottom - gap;
        if (taskbar == TaskbarHelper.Edge.Bottom) bottom = Math.Min(bottom, panel.Bottom);
        if (taskbar == TaskbarHelper.Edge.Top) top = Math.Max(top, panel.Top);

        Box At(Side side)
        {
            int x = (app.Left + app.Right - width) / 2, y = app.Top;
            switch (side)
            {
                case Side.Over: y = panel.Top - gap - height; break;
                case Side.Under: y = panel.Bottom + gap; break;
                case Side.Right: x = panel.Right + gap; break;
                case Side.Left: x = panel.Left - gap - width; break;
            }
            // Held to the screen along the panel; whether it fits away from it is looked at next.
            if (side is Side.Over or Side.Under) x = Math.Max(screen.Left + gap, Math.Min(x, screen.Right - gap - width));
            else y = Math.Max(top, Math.Min(y, bottom - height));
            return new Box(x, y, x + width, y + height);
        }

        bool Fits(Box at) => at.Left >= screen.Left && at.Right <= screen.Right && at.Top >= screen.Top && at.Bottom <= screen.Bottom
            && !others.Any(at.Meets);

        Box[] places = sides.Select(At).ToArray();
        int fits = Array.FindIndex(places, Fits);
        Box chosen = places[Math.Max(0, fits)];
        return (Math.Max(screen.Left, Math.Min(chosen.Left, screen.Right - width)),
                Math.Max(screen.Top, Math.Min(chosen.Top, screen.Bottom - height)));
    }
}
