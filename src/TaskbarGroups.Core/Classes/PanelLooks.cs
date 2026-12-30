#nullable enable annotations

using System;
using System.Drawing;

namespace TaskbarGroups.Core
{
    /// <summary>What the panel is made of: the same for every group, unless one has its own.</summary>
    public static class PanelLooks
    {
        /// <summary>What is behind it shows through, blurred. The way it has always been.</summary>
        public const string Glass = "glass";
        public const string Solid = "solid";

        /// <summary>The accent colour picked in Windows.</summary>
        public const string Accent = "accent";

        public static readonly string[] All = { Glass, Solid, Accent };

        /// <summary>The look of a group that has <paramref name="own"/>, which is empty when it goes by the settings.</summary>
        public static string Of(string? own)
            => Known(own) ?? Known(Settings.settingInfo?.panelLook) ?? Glass;

        private static string? Known(string? look) => Array.IndexOf(All, look) >= 0 ? look : null;

        /// <summary>The colour of the panel, and whether it is dark, so that the text on it is white.</summary>
        public static (Color Back, bool Dark) Colours(string look, bool lightTheme)
        {
            if (look != Accent) return lightTheme ? (Color.FromArgb(0xF3, 0xF3, 0xF3), false) : (Color.FromArgb(0x20, 0x20, 0x20), true);

            // The lightest of its dark shades that white text reads on, whatever colour it is.
            for (int shade = -1; shade > -3; shade--)
                if (WhiteOn(WindowsAccent.Shade(shade)) >= 4.5) return (WindowsAccent.Shade(shade), true);
            return (WindowsAccent.Shade(-3), true);
        }

        /// <summary>The contrast of white text on a colour, as WCAG measures it: from 1 to 21.</summary>
        internal static double WhiteOn(Color back)
        {
            static double Light(byte c) => c / 255.0 is var v && v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 1.05 / (0.2126 * Light(back.R) + 0.7152 * Light(back.G) + 0.0722 * Light(back.B) + 0.05);
        }
    }
}
