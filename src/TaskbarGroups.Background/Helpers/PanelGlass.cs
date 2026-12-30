using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// The look of a window of the panel: glass and round corners on Windows 11, and an
/// opaque square one on Windows 10. With transparency effects switched off, or when the
/// user wants it so, it is opaque on Windows 11 too.
/// </summary>
internal static class PanelGlass
{
    /// <summary>
    /// Dresses a window that has a handle already, with <paramref name="root"/> as its whole
    /// content. A window dressed before changes from one look to the other.
    /// </summary>
    public static void Dress(Window window, Border root, bool isDark, Color tint, bool wantsGlass)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        bool glass = false;

        if (WindowsVersion.IsWindows11)
        {
            int dark = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            glass = wantsGlass && TransparencyEffectsOn() && ApplyAcrylicBlur(hwnd, isDark, tint);
            if (!glass) SetAccent(hwnd, default);
        }

        if (glass)
        {
            // The tint lives in the blur itself, so nothing is painted over it.
            window.Background = Brushes.Transparent;
            root.Background = Brushes.Transparent;
        }
        else
        {
            // No glass: opaque so nothing shows through (avoids a black backdrop).
            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = Color.FromRgb(tint.R, tint.G, tint.B);
            var solid = new SolidColorBrush(Color.FromArgb(255, tint.R, tint.G, tint.B));
            window.Background = solid;
            root.Background = solid;
        }

        // Windows 10 keeps every window square, so the border goes square with it;
        // drawn round, its line would curve away inside the corners of the window.
        if (!WindowsVersion.IsWindows11) root.CornerRadius = new CornerRadius(0);
    }

    // The system backdrop that WPF-UI applies (DWMWA_SYSTEMBACKDROP_TYPE) was
    // measured never painting on this window: a borderless popup gets no acrylic
    // from it, active or not, and the panel came out flat black over a striped
    // test pattern. The accent policy is the route Windows' own taskbar flyouts
    // and apps like EarTrumpet use for borderless glass, and it does not depend on
    // the window being active, which a hover-opened flyout never is.
    private static bool ApplyAcrylicBlur(IntPtr hwnd, bool isDark, Color tint)
    {
        var source = HwndSource.FromHwnd(hwnd);
        if (source?.CompositionTarget is null) return false;
        source.CompositionTarget.BackgroundColor = Colors.Transparent;

        byte alpha = isDark ? DarkTintAlpha : LightTintAlpha;
        var accent = new AccentPolicy
        {
            AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
            // AABBGGRR, the byte order the accent policy expects.
            GradientColor = (uint)(alpha << 24 | tint.B << 16 | tint.G << 8 | tint.R)
        };
        return SetAccent(hwnd, accent);
    }

    private static bool SetAccent(IntPtr hwnd, AccentPolicy accent)
    {
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY,
                Data = ptr,
                SizeOfData = size
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    // Windows' own "Transparency effects" switch. With it off, every flyout in the
    // system goes opaque, and this one should not be the exception.
    private static bool TransparencyEffectsOn()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch { return true; }
    }

    // How much of the theme colour covers the blur, out of 255. Light needs more,
    // or dark wallpaper bleeds through and the black text loses contrast.
    private const byte DarkTintAlpha = 0x99;
    private const byte LightTintAlpha = 0xC0;

    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
