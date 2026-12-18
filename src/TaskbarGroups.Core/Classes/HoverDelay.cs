using System;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// How long the cursor rests on a group's icon before its panel opens: the waits the
    /// settings offer, and when the watcher has to look again to keep to the one chosen.
    /// </summary>
    public static class HoverDelay
    {
        /// <summary>
        /// The waits to choose from, in milliseconds, shortest first, each with the text
        /// that names it. The shortest came with issue #40. Below it a panel would open
        /// while merely crossing the taskbar, and much over a second it stops feeling like
        /// a response to what the user did. The three it joined keep their names, so
        /// nobody's choice changes meaning.
        /// </summary>
        public static readonly (int Ms, string Name)[] Choices =
        {
            (100, "Loc_Settings_DelayFastest"),
            (200, "Loc_Settings_DelayFast"),
            (400, "Loc_Settings_DelayNormal"),
            (700, "Loc_Settings_DelayRelaxed")
        };

        /// <summary>The choice nearest to a stored wait, which may have been typed by hand.</summary>
        public static int Closest(int ms)
        {
            int best = 0;
            for (int i = 1; i < Choices.Length; i++)
                if (Math.Abs(Choices[i].Ms - ms) < Math.Abs(Choices[best].Ms - ms)) best = i;
            return best;
        }

        /// <summary>
        /// In how many milliseconds to look at the cursor again, with it resting for
        /// <paramref name="waited"/> of the <paramref name="wait"/> asked for. Every
        /// <paramref name="tick"/>, except for the last look, which is due right when the
        /// wait is up. Looking only every tick rounded each wait up to the next one, and
        /// 200 ms were in fact 250.
        /// </summary>
        public static int NextLook(double waited, int wait, int tick)
            => (int)Math.Clamp(Math.Ceiling(wait - waited), 1, tick);
    }
}
