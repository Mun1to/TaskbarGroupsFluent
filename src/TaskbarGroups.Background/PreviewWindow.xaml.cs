using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Background.Models;

namespace TaskbarGroups.Background;

/// <summary>
/// The windows of an open program, live, beside the panel it is in: a click goes to one
/// and its X closes it, as in the previews of the taskbar. It never takes the focus. The
/// panel decides when it shows and when it goes, see PopupWindow.Previews.cs.
///
/// The pictures are Windows' own (DWM thumbnails): it draws them straight into this
/// window, moving, at no cost to this process. That needs a window with no per-pixel
/// transparency, which is what the panel's glass is made without too.
/// </summary>
public partial class PreviewWindow : Window
{
    private readonly bool _isDark;
    private readonly Color _tint;
    private readonly bool _glass;
    private readonly Action<IntPtr> _goTo;
    private readonly Dictionary<PreviewCard, IntPtr> _pictures = new();
    private List<PreviewCard> _cards = new();

    /// <summary>For tests, which hide it before it can be seen.</summary>
    internal static Action<IntPtr>? Made { get; set; }

    /// <param name="goTo">Run with the window that was picked.</param>
    internal PreviewWindow(PopupWindow panel, bool isDark, Color tint, bool glass, Action<IntPtr> goTo)
    {
        InitializeComponent();
        _isDark = isDark;
        _tint = tint;
        _glass = glass;
        _goTo = goTo;
        Resources.MergedDictionaries.Add(panel.Resources);
        // Owned, so it stays over the panel and goes with it.
        Owner = panel;
        Left = Top = PopupWindow.OffScreen;
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    internal bool Is(IntPtr hwnd) => hwnd != IntPtr.Zero && hwnd == Handle;

    internal PreviewPlace.Box Place
        => GetWindowRect(Handle, out RECT r) ? new(r.Left, r.Top, r.Right, r.Bottom) : default;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Never the active window, not even when clicked, and out of Alt+Tab.
        SetWindowLongW(Handle, GWL_EXSTYLE, GetWindowLongW(Handle, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        // The style alone still lets the click say it wants to be active: this answers no.
        HwndSource.FromHwnd(Handle)?.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (message != WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true;
            return MA_NOACTIVATE;
        });
        PanelGlass.Dress(this, RootBorder, _isDark, _tint, _glass);
        Made?.Invoke(Handle);
    }

    /// <summary>
    /// Shows <paramref name="cards"/>, in place of any it had, one next to another or one
    /// under another, on a screen of <paramref name="room"/> pixels, where
    /// <paramref name="place"/> says for the size it ends up with. Like the panel, it is
    /// painted before it is seen.
    /// </summary>
    /// <param name="app">The app's name, if its panel does not say it.</param>
    /// <param name="panelWidth">In pixels: a list of names is as wide as the panel it comes from.</param>
    internal void Show(string? app, List<PreviewCard> cards, bool down, int panelWidth, (int Width, int Height) room,
        Func<int, int, (int X, int Y)> place)
    {
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        bool cloaked = UnseenPaint.Cloak(hwnd, true);
        try
        {
            DropPictures();
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (scale <= 0) scale = 1;

            foreach (var card in cards) TakePicture(hwnd, card, scale, sameWidth: down);
            double needed = Edges + (down ? cards.Count * CardHeight : cards.Sum(c => c.Width + 4));
            bool pictures = needed <= (down ? room.Height : room.Width) / scale - 24;
            AppName.Text = app;
            AppName.Visibility = string.IsNullOrEmpty(app) ? Visibility.Collapsed : Visibility.Visible;
            AppName.MaxWidth = down || !pictures ? BiggestPicture.Width : double.PositiveInfinity;
            Resources["LineWidth"] = Math.Clamp(panelWidth / scale - LineEdges, 230, 400);
            Cards.ItemTemplate = (DataTemplate)Resources[pictures ? "Card" : "Line"];
            Cards.ItemsPanel = (ItemsPanelTemplate)Resources[pictures && !down ? "Across" : "Down"];
            Cards.ItemsSource = _cards = cards;
            Scroll.MaxHeight = pictures ? double.PositiveInfinity : Math.Max(160, room.Height / scale * 0.7);
            Scroll.ScrollToTop();

            if (!IsVisible) Show();
            // Asked for again: WPF keeps the size it had while there was no window.
            SizeToContent = SizeToContent.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            UpdateLayout();

            PreviewPlace.Box now = Place;
            var (x, y) = place(now.Width, now.Height);
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            if (pictures) ShowPictures(scale);
            UnseenPaint.Finish(Dispatcher);
        }
        finally { if (cloaked) UnseenPaint.Cloak(hwnd, false); }
    }

    /// <summary>Puts it away. It is kept for the next app the mouse rests on.</summary>
    internal void PutAway()
    {
        if (!IsVisible) return;
        Hide();
        DropPictures();
        Cards.ItemsSource = null;
        _cards = new();
    }

    /// <summary>
    /// The windows of the cards that are still open, with their names as they are now.
    /// Whoever closed the others, this preview or the user, they are not to be shown.
    /// </summary>
    internal List<PreviewCard> StillOpen()
    {
        foreach (var card in _cards)
        {
            string title = ProgramWindow.Title(card.Window);
            if (title.Length > 0) card.Title = title;
        }
        return _cards.FindAll(c => ProgramWindow.IsThere(c.Window));
    }

    internal int CardCount => _cards.Count;

    // The room a picture has, what a card takes one under another as it is laid out in the
    // XAML, and what the window adds around them and around a line of the list.
    private static readonly Size BiggestPicture = new(200, 120);
    private const double CardHeight = 168, Edges = 10, NarrowestCard = 152, LineEdges = 24;

    // The whole window, as big as fits, but never blown up. A card is as wide as what is in it.
    private void TakePicture(IntPtr hwnd, PreviewCard card, double scale, bool sameWidth)
    {
        double width = BiggestPicture.Width, height = BiggestPicture.Height;
        if (DwmRegisterThumbnail(hwnd, card.Window, out IntPtr picture) == 0)
        {
            DwmQueryThumbnailSourceSize(picture, out SIZE size);
            // Of a minimized one there is what it showed last, or a small stand-in with
            // nothing of it (measured: 250 by 148 for a browser), told by its size.
            if (card.HasNoPicture) card.HasNoPicture = !ProgramWindow.IsAsBigAs(card.Window, size.Width, size.Height);
            if (card.HasNoPicture) DwmUnregisterThumbnail(picture);
            else _pictures[card] = picture;
            if (!card.HasNoPicture && size.Width > 0 && size.Height > 0)
            {
                double fit = Math.Min(1 / scale, Math.Min(width / size.Width, height / size.Height));
                (width, height) = (size.Width * fit, size.Height * fit);
            }
        }
        card.PictureWidth = width;
        card.PictureHeight = height;
        card.Width = Math.Max(NarrowestCard, sameWidth ? BiggestPicture.Width : width) + 16;
    }

    private void ShowPictures(double scale)
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            if (!_pictures.TryGetValue(_cards[i], out IntPtr picture)
                || Cards.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter { ContentTemplate: { } template } container
                || template.FindName("Picture", container) is not FrameworkElement frame) continue;

            Point a = frame.TranslatePoint(new Point(0, 0), this), b = frame.TranslatePoint(new Point(frame.ActualWidth, frame.ActualHeight), this);
            var how = new ThumbnailProperties
            {
                Flags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY,
                Destination = new RECT
                {
                    Left = (int)Math.Round(a.X * scale), Top = (int)Math.Round(a.Y * scale),
                    Right = (int)Math.Round(b.X * scale), Bottom = (int)Math.Round(b.Y * scale)
                },
                Opacity = 255,
                Visible = 1
            };
            DwmUpdateThumbnailProperties(picture, ref how);
        }
    }

    private void DropPictures()
    {
        foreach (IntPtr picture in _pictures.Values) DwmUnregisterThumbnail(picture);
        _pictures.Clear();
    }

    protected override void OnClosed(EventArgs e)
    {
        DropPictures();
        base.OnClosed(e);
    }

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PreviewCard card }) _goTo(card.Window);
    }

    // The middle button closes, as on the taskbar.
    private void Card_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement { DataContext: PreviewCard card }) Close(card);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        // It is inside the card, whose click goes to the window.
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: PreviewCard card }) Close(card);
    }

    // Its card goes once the window does: it may ask about what is not saved first, and
    // that dialog takes the focus and puts the panel away. One that cannot be asked, since
    // it runs as administrator, is brought to the front to be closed there.
    private void Close(PreviewCard card)
    {
        if (!ProgramWindow.Close(card.Window)) _goTo(card.Window);
    }

    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010;
    private const int WM_MOUSEACTIVATE = 0x21;
    private static readonly IntPtr MA_NOACTIVATE = new(3);
    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct ThumbnailProperties
    {
        public int Flags;
        public RECT Destination, Source;
        public byte Opacity;
        public int Visible;
        public int ClientAreaOnly;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr on, IntPtr of, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out SIZE size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties how);
}
