using System;
using System.Drawing;
using Microsoft.Win32;

namespace TaskbarGroups.Core
{
    /// <summary>The accent colour picked in Windows, in the shades Windows makes of it.</summary>
    public static class WindowsAccent
    {
        // Windows' own blue, from the lightest shade to the darkest, for when there is no palette.
        private static readonly int[] Blue = { 0x99EBFF, 0x4CC2FF, 0x0091F8, 0x0078D4, 0x0067C0, 0x003E92, 0x001A68 };

        /// <summary>
        /// The accent, <paramref name="lighter"/> steps lighter than the one picked, or
        /// darker below zero: up to three either way. On a dark background Windows itself
        /// uses the lighter ones, and on a light one the darker, so that they read.
        /// </summary>
        public static Color Shade(int lighter)
        {
            int step = Math.Clamp(3 - lighter, 0, Blue.Length - 1);
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
                if (key?.GetValue("AccentPalette") is byte[] palette && palette.Length >= 32)
                    return Color.FromArgb(palette[step * 4], palette[step * 4 + 1], palette[step * 4 + 2]);
            }
            catch { /* no palette: Windows' default below */ }
            return Color.FromArgb(0xFF, Color.FromArgb(Blue[step]));
        }
    }
}
