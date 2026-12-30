using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Background.Models;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background;

/// <summary>
/// When the windows of an open app are shown beside the panel, and when they go. The
/// panel on the taskbar looks after the one preview there is for itself and for every
/// subgroup open beside it, and that preview counts as part of the panel.
/// </summary>
public partial class PopupWindow
{
    /// <summary>
    /// How long the mouse has to stay on something for the preview to change: to come out,
    /// to become another app's or to go. It is what lets the mouse cross other apps on its
    /// way to the preview, and what Windows waits before its own.
    /// </summary>
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(400);

    private PreviewWindow? _preview;

    // The app whose windows are on show or being looked up, and the one the mouse is on.
    private PopupItem? _previewOf, _restingOn;
    private DateTime _restingSince;

    private static bool PreviewsWanted => Settings.settingInfo?.windowPreviews != false;

    /// <summary>Called as the panel keeps watch, every 50 ms while it is on screen.</summary>
    private void WatchPreviews()
    {
        if (!PreviewsWanted) return;
        FollowClosed();

        // Something is being pressed or dragged, or the panel is still on its way in.
        if (!MouseAt(out POINT p) || _frame is not null || ButtonDown(VK_LBUTTON) || ButtonDown(VK_RBUTTON))
        {
            _restingSince = DateTime.UtcNow;
            return;
        }
        if (CursorIsOverPreview(p, 0)) { _restingOn = _previewOf; return; }

        var (panel, button) = AppAt(p);
        var item = button?.Tag as PopupItem;
        // The subgroup open beside a panel is where the preview would go.
        if (item is { HasWindows: false } || panel?._child is not null) item = null;

        if (!ReferenceEquals(item, _restingOn))
        {
            _restingOn = item;
            _restingSince = DateTime.UtcNow;
        }
        if (ReferenceEquals(item, _previewOf) || DateTime.UtcNow - _restingSince < PreviewDelay) return;

        if (item is null) HidePreview();
        else LookUpWindows(panel!, button!, item);
    }

    /// <summary>The app under a point of the screen, and the panel it is in.</summary>
    private (PopupWindow? Panel, Button? Button) AppAt(POINT p)
    {
        foreach (var w in Family().Reverse())
        {
            if (!BoxOf(w).Contains(p.X, p.Y)) continue;
            DependencyObject? hit = VisualTreeHelper.HitTest(w, w.PointFromScreen(new Point(p.X, p.Y)))?.VisualHit;
            for (; hit is not null; hit = VisualTreeHelper.GetParent(hit))
                if (hit is Button { Tag: PopupItem } button) return (w, button);
            return (w, null);
        }
        return (null, null);
    }

    // Looked up again for each preview: the mark is from when the panel opened. Away from
    // the panel, as reading the app's shortcut can wait on a drive.
    private void LookUpWindows(PopupWindow panel, Button button, PopupItem item)
    {
        _previewOf = item;
        int listing = panel._listing;
        ImageSource? icon = item.Icon;
        string close = UiPreferences.Say("Close window", "Cerrar ventana", "Закрыть окно", "关闭窗口");
        string minimized = UiPreferences.Say("Minimized", "Minimizada", "Свернуто", "已最小化");
        OnAThreadOfItsOwn("window-previews", () =>
        {
            var cards = ProgramWindow.Running().WindowsOf(item.Shortcut).Select(w => new PreviewCard
            {
                Window = w,
                Title = ProgramWindow.Title(w),
                Icon = icon,
                HasNoPicture = ProgramWindow.IsMinimized(w),
                NoPictureText = minimized,
                CloseName = close
            }).ToList();
            Dispatcher.BeginInvoke(() =>
            {
                if (panel._listing != listing || _closing || !ReferenceEquals(_previewOf, item)) return;
                // The mouse left it while its drive was waking up.
                if (cards.Count == 0 || !ReferenceEquals(_restingOn, item)) { HidePreview(); return; }
                ShowPreview(panel, button, cards);
            });
        });
    }

    private void ShowPreview(PopupWindow panel, Button button, List<PreviewCard> cards)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        RECT area = WorkAreaOf(new WindowInteropHelper(panel).Handle, scale);
        var screen = new PreviewPlace.Box(area.Left, area.Top, area.Right, area.Bottom);

        Point a = button.PointToScreen(new Point(0, 0)), b = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
        var app = new PreviewPlace.Box((int)a.X, (int)a.Y, (int)b.X, (int)b.Y);
        var others = Family().Where(w => !ReferenceEquals(w, panel)).Select(BoxOf).ToList();

        _preview ??= new PreviewWindow(this, _isDark, _tint, _look == PanelLooks.Glass, GoToWindow);
        // Lit while its windows are out, as the entry of an open subgroup is.
        Light(button);
        bool named = panel._category.ShowLabels || PanelLayouts.IsList(panel._category.PanelLayout);
        string? name = named ? null : (button.Tag as PopupItem)?.DisplayName;
        _preview.Show(name, cards, PreviewPlace.IsBeside(BoxOf(panel), _bar.Edge), BoxOf(panel).Width, (screen.Width, screen.Height), (width, height) =>
            PreviewPlace.Of(BoxOf(panel), app, width, height, others, screen, _bar.Edge, (int)Math.Round(8 * scale)));
        _showAgain = left => ShowPreview(panel, button, left);
    }

    // The same preview with fewer windows, in its place again.
    private Action<List<PreviewCard>>? _showAgain;

    // A window that is gone takes its card with it, and the last one the preview and the mark.
    private void FollowClosed()
    {
        if (_preview is not { IsVisible: true } preview) return;
        var left = preview.StillOpen();
        if (left.Count == preview.CardCount) return;
        if (left.Count > 0) { _showAgain?.Invoke(left); return; }

        var item = _previewOf;
        HidePreview();
        if (item is null) return;
        item.HasWindows = false;
        item.Running = RunningState.Closed;
    }

    private Button? _lit;

    private void Light(Button? button)
    {
        _lit?.ClearValue(BackgroundProperty);
        _lit = button;
        button?.SetResourceReference(BackgroundProperty, "FlyoutHoverBrush");
    }

    private void HidePreview()
    {
        Light(null);
        _previewOf = null;
        _showAgain = null;
        _preview?.PutAway();
    }

    private void GoToWindow(IntPtr window)
    {
        // While this process still has the right to: it goes with the panel.
        ProgramWindow.BringToFront(window);
        CloseOnce();
    }

    private bool CursorIsOverPreview(POINT p, int margin)
        => Root._preview is { IsVisible: true } preview && preview.Place.Contains(p.X, p.Y, margin);

    private static PreviewPlace.Box BoxOf(PopupWindow w)
        => GetWindowRect(new WindowInteropHelper(w).Handle, out RECT r) ? new(r.Left, r.Top, r.Right, r.Bottom) : default;

    // An open app says what it is in its preview: its name on top of that would only cover it.
    private void Item_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (PreviewsWanted && _child is null && e.OriginalSource is FrameworkElement { DataContext: PopupItem { HasWindows: true } })
            e.Handled = true;
    }

    private static void OnAThreadOfItsOwn(string name, Action work)
    {
        var thread = new System.Threading.Thread(() => { try { work(); } catch { /* no preview this time */ } })
        { IsBackground = true, Name = name };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }
}
