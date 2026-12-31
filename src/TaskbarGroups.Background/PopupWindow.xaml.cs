using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Background.Models;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background;

/// <summary>
/// Borderless flyout shown above the taskbar with the group's shortcuts.
/// Launches an app on click and closes when it loses focus.
/// </summary>
public partial class PopupWindow : Window
{
    // Not readonly: a warm flyout is reused, and each showing brings a new group
    // and a new icon to sit above.
    private Category _category;
    private HoverAnchor? _anchor;
    private System.Drawing.Point? _clickPosition;
    private System.Threading.Tasks.Task<System.Drawing.Point>? _buttonLookup;

    // The group's icon on the desktop when it was opened from there: around the pointer,
    // which is on it, until Explorer says where exactly.
    private System.Drawing.Rectangle? _desktopIcon;
    private System.Threading.Tasks.Task<System.Drawing.Rectangle?>? _iconLookup;

    private void BeginClickPosition(string group, System.Drawing.Point? origin, bool coldStart, bool fromTray, string? desktopIcon)
    {
        _clickPosition = origin;
        _buttonLookup = null;
        _heldAt = null;
        _desktopIcon = null;
        _iconLookup = null;
        if (origin is not { } point) return;

        if (desktopIcon is not null)
        {
            const int Around = 40;
            _desktopIcon = InOwnPixels(new System.Drawing.Rectangle(point.X - Around, point.Y - Around, 2 * Around, 2 * Around));
            _iconLookup = DesktopIcons.Find(desktopIcon);
            return;
        }

        // A click on the group's icon by the clock opens right there. The same group
        // can be pinned on the taskbar too, and following it to its button put the
        // panel over the pinned one instead (issue #36).
        if (fromTray) return;

        // A warm click that stayed on a button read in the last two seconds opens
        // immediately at the button's centre without waiting on UI Automation. Sliding away along the
        // taskbar, leaving it, or opening via Win+number misses the cached button
        // and runs a live lookup in parallel with panel layout; a cold start always
        // runs the lookup because WPF startup easily hides its cost.
        if (!coldStart && TaskbarHelper.TryCachedClickPosition(group, point, out var cached))
        {
            _clickPosition = cached;
            return;
        }

        _buttonLookup = TaskbarHelper.FindClickPosition(group, point);
    }
    // The taskbar this panel opened from. Worked out once, on the way in: the cursor
    // has every right to be on another screen by the time the panel leaves.
    private TaskbarHelper.TaskbarInfo _bar;

    // The spot on it that this panel sits over: the middle of its button, mostly.
    private (int X, int Y) _openedAt;

    // The same for a panel opened by hover that a click left open: with no anchor any
    // more and no click of its own, it would otherwise go by the mouse.
    private (int X, int Y)? _heldAt;

    private string _look = "";
    private bool _darkMenus;
    private Color _tint = Color.FromRgb(0x20, 0x20, 0x20);
    private bool _isDark = true;
    private DispatcherTimer? _guard;
    private bool _hadFocus;
    private bool _mouseWentUp;
    private bool _closing;
    private bool _menuOpen;
    private DateTime? _cursorLeftAt;

    // A group inside this one opens beside it, as a submenu (issue #5). Only the
    // panel on the taskbar keeps watch; the ones opened from it count as part of
    // it, so moving the focus or the cursor between them closes nothing.
    private PopupWindow? _parent;
    private PopupWindow? _child;
    private FrameworkElement? _source;
    private ProgramShortcut? _sourceShortcut;
    private bool _ranCommand;

    // A folder group lists its names at once and fills in the icons, and which of
    // its folders hold anything, from a thread of its own (issue #9). Each listing
    // gets a number, so a thread still working on the last one stops touching it.
    private volatile int _listing;

    // What the panel lists: the group's own entries, or what was in its folder.
    private int _itemCount;

    /// <summary>
    /// How long the cursor may wander off a hover-opened flyout before it closes.
    /// Long enough to cross the gap between the icon and the panel, or to overshoot
    /// it slightly, and short enough that it never feels left behind.
    /// </summary>
    private static readonly TimeSpan HoverGrace = TimeSpan.FromMilliseconds(600);

    /// <summary>Slack around the panel and the icon, so their edges are forgiving.</summary>
    private const int HoverMargin = 16;

    /// <summary>
    /// Somewhere off every screen. A warm flyout is rendered here first so that all
    /// the slow parts, laying out and painting for the first time, are already paid
    /// for by the time the user rests on an icon.
    /// </summary>
    public const double OffScreen = PanelClick.OffScreen;

    /// <summary>
    /// True while this window is being kept warm for reuse. Dismissing it then
    /// hides it and leaves the process listening, rather than shutting down.
    /// </summary>
    public bool Reusable { get; set; }

    /// <summary>True while a warm flyout is waiting off screen rather than showing a group.</summary>
    public bool IsParked => Left <= OffScreen / 2;

    public PopupWindow(Category category, HoverAnchor? anchor = null, System.Drawing.Point? origin = null, bool fromTray = false, string? desktopIcon = null)
    {
        InitializeComponent();
        _category = category;
        _anchor = anchor?.InOwnPixels();
        BeginClickPosition(category.Name, origin, coldStart: true, fromTray, desktopIcon);

        // Opened by hover, so it must appear without taking the keyboard. Not
        // calling Activate() is not enough: Show() activates by default, and it was
        // measured doing exactly that, which both stole the focus from whatever the
        // user was typing in and left the panel unable to close, since its only way
        // out was losing a focus that moving the mouse never takes away. A click
        // inside still activates it, which is when the user does mean it.
        if (_anchor is not null) ShowActivated = false;

        ApplyTheme();
        // The items first: how a folder group lays out depends on how much it holds.
        LoadItems();
        ApplyAppearance();

        Loaded += OnLoadedPosition;
        // Also raised when the focus only moves to a subgroup opened beside this
        // panel, or back from one, so where it went is looked at once it got there.
        Deactivated += (_, _) => Dispatcher.BeginInvoke(DismissIfFocusLeft, DispatcherPriority.Background);
        PreviewKeyDown += OnKey;
        ItemsHost.PreviewMouseRightButtonUp += Item_RightClick;
        ItemsHost.AddHandler(ToolTipOpeningEvent, new System.Windows.Controls.ToolTipEventHandler(Item_ToolTipOpening));
        MouseRightButtonUp += Background_RightClick;
        AllowDrop = true;
        DragOver += OnDragOver;
        DragLeave += (_, _) => MarkDropTarget(false);
        Drop += OnDrop;
        Closed += (_, _) =>
        {
            _listing++;
            _guard?.Stop();
            StopSlide();
            // A subgroup goes on its own; the panel it came from carries on.
            if (_parent is null) Application.Current.Shutdown();
        };
    }

    /// <summary>The panel on the taskbar this one was opened from, or itself.</summary>
    private PopupWindow Root
    {
        get
        {
            var w = this;
            while (w._parent is not null) w = w._parent;
            return w;
        }
    }

    /// <summary>Every panel open in the cascade, from the one on the taskbar outwards.</summary>
    private System.Collections.Generic.IEnumerable<PopupWindow> Family()
    {
        for (var w = Root; w is not null; w = w._child) yield return w;
    }

    private bool InFamily(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        foreach (var w in Family())
            if (new WindowInteropHelper(w).Handle == hwnd) return true;
        return Root._preview?.Is(hwnd) == true;
    }

    private void DismissIfFocusLeft()
    {
        if (_closing || InFamily(GetForegroundWindow())) return;
        var root = Root;
        if (root.AwaitsItsClick()) return;
        if (!root.Reusable || !root.IsParked)
        {
            root.NoteTaskbarPress();
            root.CloseOnce();
        }
    }

    /// <summary>
    /// Closing because the mouse went down on the taskbar, or on the icon on the desktop
    /// this panel was opened from: if that press was on this group's button, the launch it
    /// is about to make must not open the panel again (issue #17). A panel opened by hover is left out: its button was never
    /// clicked to open it, so a click there means "open", not "close".
    /// </summary>
    private void NoteTaskbarPress()
    {
        if (_parent is not null || _anchor is not null) return;
        if (MouseOnTaskbar() || (_desktopIcon is { } icon && MouseAt(out POINT p) && icon.Contains(p.X, p.Y)))
            ClickToggle.Remember(_category.Name);
    }

    /// <summary>
    /// Whether the cursor is on the button this panel was opened from by hover, so a
    /// press there is a click on its way to <see cref="HoldOpen"/>. Closing for it
    /// only had the panel vanish and come right back (issue #47).
    ///
    /// Only for the panel kept loaded, which is the one that click reaches. Left to
    /// hover either way: if no click arrives, it still goes once the cursor does.
    /// </summary>
    private bool AwaitsItsClick()
    {
        if (!Reusable || _parent is not null || _anchor is null || IsParked) return false;
        if (!MouseAt(out POINT p) || !_anchor.Contains(p.X, p.Y) || !MouseOnTaskbar()) return false;
        _hadFocus = false;
        return true;
    }

    /// <summary>
    /// A click on the button of the group this panel already shows by hover: it stays
    /// where it is and becomes a clicked one, with the focus, so it waits for the user
    /// instead of for the cursor and the next click closes it (issue #47). False when
    /// it is not showing that group by hover, and then it has to be shown.
    /// </summary>
    public bool HoldOpen(string group)
    {
        if (IsParked || _closing || _anchor is null || !CursorIsInHoverZone()
            || !string.Equals(_category.Name, group, StringComparison.OrdinalIgnoreCase)) return false;

        _heldAt = OpeningPoint();
        _anchor = null;
        _hadFocus = false;
        _mouseWentUp = false;
        _cursorLeftAt = null;
        System.Linq.Enumerable.Last(Family()).TakeFocus();
        return true;
    }

    /// <summary>
    /// Whether hovering <paramref name="button"/> asks for what is on screen already:
    /// this group, opened from that very button. Showing it again put the panel away
    /// and brought it back, a flicker each time the mouse stopped on the icon (issue
    /// #48), and turned one the user had clicked into one that closes by itself.
    /// </summary>
    public bool AlreadyShows(string group, HoverAnchor button)
    {
        if (IsParked || _closing || !string.Equals(_category.Name, group, StringComparison.OrdinalIgnoreCase)) return false;

        HoverAnchor here = button.InOwnPixels();
        if (!here.Contains(_openedAt.X, _openedAt.Y)) return false;
        if (_anchor is not null) _anchor = here;
        return true;
    }

    // Follow the Windows light/dark setting: a light panel with dark text under a
    // light theme, a dark panel with white text under a dark one. The template
    // binds text/border/hover to these window resources via DynamicResource. In every
    // showing, since a warm panel goes from one group to another, each with its look, and
    // lives through the changes of Windows' own colours.
    private void ApplyTheme()
    {
        bool light = IsLightTheme();
        string look = PanelLooks.Of(_category.PanelLook);
        var (back, dark) = PanelLooks.Colours(look, light);
        Color tint = Color.FromRgb(back.R, back.G, back.B);
        if (look == _look && tint == _tint && dark == _isDark && _darkMenus == !light) return;
        (_look, _tint, _isDark, _darkMenus) = (look, tint, dark, !light);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) PanelGlass.Dress(this, RootBorder, _isDark, _tint, look == PanelLooks.Glass);
        // It was made in the colours of before.
        HidePreview();
        _preview?.Close();
        _preview = null;

        Resources["FlyoutTextBrush"] = Frozen(_isDark ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A));
        Resources["FlyoutTipBrush"] = Frozen(_isDark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xF9, 0xF9, 0xF9));
        Resources["FlyoutTipEdgeBrush"] = Frozen(_isDark ? Color.FromRgb(0x45, 0x45, 0x45) : Color.FromRgb(0xD6, 0xD6, 0xD6));
        Resources["FlyoutBorderBrush"] = Frozen(_isDark
            ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        Resources["FlyoutHoverBrush"] = Frozen(_isDark
            ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0x00, 0x00, 0x00));
        Resources["FlyoutPressBrush"] = Frozen(_isDark
            ? Color.FromArgb(0x11, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x22, 0x00, 0x00, 0x00));
        Resources["FlyoutLineBrush"] = Frozen(_isDark
            ? Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0x00, 0x00, 0x00));
        // The mark of an open program, in the shade of the accent the taskbar uses, and
        // of a minimized one, in its grey.
        var accent = WindowsAccent.Shade(look == PanelLooks.Accent ? 3 : _isDark ? 2 : -1);
        Resources["FlyoutRunningBrush"] = Frozen(Color.FromRgb(accent.R, accent.G, accent.B));
        Resources["FlyoutMinimizedBrush"] = Frozen(_isDark
            ? Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x90, 0x00, 0x00, 0x00));
        // The strip at the bottom that holds the group's name: a shade darker than the
        // panel, as the Start menu's is.
        Resources["FlyoutFooterBrush"] = Frozen(_isDark
            ? Color.FromArgb(0x40, 0x00, 0x00, 0x00) : Color.FromArgb(0x0C, 0x00, 0x00, 0x00));
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // A warm flyout is reused across groups, so every showing sets all of this
    // again rather than trusting what the previous group left behind.
    private void ApplyAppearance()
    {
        // A folder can hold hundreds of things, and a single row of them would run
        // off the screen: past a dozen it wraps like the grid.
        string layout = _category.IsFolderGroup && PanelLayouts.IsRow(_category.PanelLayout) && _itemCount > 12
            ? PanelLayouts.Grid
            : _category.PanelLayout;
        var plan = PanelLayouts.Plan(layout, _category.ShowLabels, _category.Width, _itemCount);
        ItemsHost.ItemsPanel = (System.Windows.Controls.ItemsPanelTemplate)Resources[plan.Panel + "Panel"];
        ItemsHost.ItemTemplate = null;
        ItemsHost.ItemTemplateSelector = new PopupItemTemplates
        {
            App = (DataTemplate)Resources[plan.Template],
            Separator = (DataTemplate)Resources[plan.Panel == "Row" ? "SeparatorDown" : "SeparatorAcross"]
        };
        ItemsHost.MaxWidth = plan.MaxWidth;
        // A whole row of cells, so a separator in a grid sits on a line of its own;
        // in a column it simply stretches across.
        Resources["SeparatorRowWidth"] = double.IsInfinity(plan.MaxWidth) ? double.NaN : plan.MaxWidth - 1;

        // Scaled as a whole, names included, so a bigger icon keeps its proportions
        // with the text under it. MaxWidth is in the unscaled units, which is what
        // keeps the column count the same at every size.
        double scale = PanelLayouts.Scale(_category.IconScale);
        ItemsHost.LayoutTransform = scale == 1.0 ? Transform.Identity : new ScaleTransform(scale, scale);

        // The apps' names at the group's own text size (issue #36).
        double text = PanelLayouts.TextScale(_category.TextScale);
        Resources["TileLabelSize"] = PanelLayouts.TileLabelSize * text;
        Resources["LineLabelSize"] = PanelLayouts.LineLabelSize * text;

        bool bottom = PanelLayouts.IsBottom(_category.HeaderPosition);
        System.Windows.Controls.DockPanel.SetDock(HeaderBar,
            bottom ? System.Windows.Controls.Dock.Bottom : System.Windows.Controls.Dock.Top);
        // At the bottom, a strip from edge to edge (the panel's padding undone) in a
        // shade of its own, as in the Start menu and the quick settings (issue #36);
        // at the top, the name sits over the apps as it always has.
        HeaderBar.Margin = bottom ? new Thickness(-10, 8, -10, -10) : new Thickness(8, 0, 0, 4);
        HeaderBar.Padding = bottom ? new Thickness(18, 8, 10, 8) : new Thickness(0);
        double corner = bottom && WindowsVersion.IsWindows11 ? 7 : 0;
        HeaderBar.CornerRadius = new CornerRadius(0, 0, corner, corner);
        HeaderBar.BorderThickness = bottom ? new Thickness(0, 1, 0, 0) : new Thickness(0);
        if (bottom)
        {
            HeaderBar.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "FlyoutFooterBrush");
            HeaderBar.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "FlyoutBorderBrush");
        }
        else
        {
            HeaderBar.ClearValue(System.Windows.Controls.Border.BackgroundProperty);
            HeaderBar.ClearValue(System.Windows.Controls.Border.BorderBrushProperty);
        }
        HeaderBar.Visibility = _category.ShowHeader ? Visibility.Visible : Visibility.Collapsed;
        HeaderText.Text = _category.Name;
        EditButton.ToolTip = UiPreferences.Say("Edit group", "Editar grupo", "Изменить группу", "编辑分组");
        // A folder's panel opens the folder itself here: opening everything in the
        // Control Panel at once is nobody's idea of a shortcut.
        bool folder = _category.IsFolderGroup;
        OpenAllButton.Visibility = folder || _category.ShortcutList?.Exists(s => !s.IsSeparator) == true
            ? Visibility.Visible : Visibility.Collapsed;
        OpenAllButton.ToolTip = folder
            ? UiPreferences.Say("Open the folder", "Abrir la carpeta", "Открыть папку", "打开文件夹")
            : ItemMenu.OpenAll;
        // Only a glyph to the eye, so their name has to be said to whoever hears the panel.
        System.Windows.Automation.AutomationProperties.SetName(EditButton, (string)EditButton.ToolTip);
        System.Windows.Automation.AutomationProperties.SetName(OpenAllButton, (string)OpenAllButton.ToolTip);
        OpenAllGlyph.Text = folder ? "" : "";
    }

    // Opens every app in the group, for the times the whole set is wanted at once:
    // a work session, a game launcher and its chat, and so on.
    private void OpenAll_Click(object sender, RoutedEventArgs e)
    {
        if (OpenWholeGroup(_category) is { } all) AskToOpen(all);
        else Root.CloseOnce();
    }

    /// <summary>
    /// Opens all there is in a group, or the folder it shows. If that is so much that it has
    /// to be asked first, it opens nothing and returns what there is to ask for.
    /// </summary>
    internal static OpenAll? OpenWholeGroup(Category group)
    {
        if (group.IsFolderGroup)
        {
            ShellFolder.Open(group.FolderSource);
            return null;
        }
        var all = new OpenAll(group.ShortcutList, ProgramWindow.Running());
        if (all.Asks) return all;
        Open(all);
        return null;
    }

    private static void Open(OpenAll all) => all.Run(Launch, (entry, window) =>
    {
        if (!ProgramWindow.BringToFront(window)) return false;
        Launches.Shown(entry.FilePath);
        return true;
    });

    // A question is over the panel, which was opened for nothing else.
    private bool _asking, _openedToAsk;

    // Asked over the middle of the panel, which fades behind the question.
    private void AskToOpen(OpenAll all)
    {
        if (_menuOpen || OwnMenuOpen) return;
        Root.HidePreview();
        TakeFocus();

        System.Windows.Controls.ContextMenu? menu = null;
        menu = ItemMenu.Ask(this, all.Question, ItemMenu.Open, ItemMenu.Cancel, _darkMenus, yes =>
        {
            menu!.IsOpen = false;
            if (!yes) { EndQuestion(); return; }
            _asking = false;
            Dispatcher.BeginInvoke(() => { Open(all); Root.CloseOnce(); }, DispatcherPriority.Background);
        });
        menu.PlacementTarget = ItemsScroll;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
        // Its shadow takes more room below than above.
        menu.VerticalOffset = 8;
        if (System.Windows.Input.InputManager.Current.MostRecentInputDevice is System.Windows.Input.KeyboardDevice) LightFirstLine(menu);
        _asking = true;
        ContentHost.Opacity = 0.35;
        _menu = menu;
        menu.IsOpen = true;
    }

    // Told not to, or left without an answer.
    private void EndQuestion()
    {
        if (!_asking) return;
        _asking = false;
        ShowContent();
        if (_openedToAsk) Root.CloseOnce();
    }

    /// <summary>The same for "Open all" from outside the panel: it is only opened to ask, once it is in its place.</summary>
    internal void OnlyAskToOpen(OpenAll all)
    {
        _openedToAsk = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            if (_frame is not null) return;
            timer.Stop();
            if (_openedToAsk && !_closing) AskToOpen(all);
        };
        timer.Start();
    }

    // The pencil in the header: open this group's editor in the main app, and get
    // out of the way. A folder opened beside a folder group is no group of its
    // own, so its pencil edits the group it came from.
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var psi = new ProcessStartInfo(Paths.MainApplication) { UseShellExecute = false };
            psi.ArgumentList.Add("--edit");
            psi.ArgumentList.Add(_category.IsVirtual ? Root._category.Name : _category.Name);
            Process.Start(psi);
        }
        catch
        {
            // No app to open: the panel still closes, as any click in it does.
        }
        Root.CloseOnce();
    }

    // A per-pixel transparent (AllowsTransparency) window is software-rendered and
    // can show a frozen frame until something forces a repaint. Instead this is a
    // normal GPU-composited window with the glass painted behind it by DWM, and
    // rounded corners on Windows 11; elsewhere, or with transparency effects
    // switched off in Windows, it is an opaque rounded panel. Either way it never
    // freezes, and it follows the system theme.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;

        // Out of Alt+Tab, like Windows' own flyouts (issue #21). Not being in the
        // taskbar is not enough: Alt+Tab still listed the panel, and the warm one,
        // waiting off every screen, showed there all the time and switched to nothing.
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);

        PanelGlass.Dress(this, RootBorder, _isDark, _tint, _look == PanelLooks.Glass);
    }

    // WPF sizes the window once while it is still creating it, and at that moment
    // Windows holds it to the minimum width of a window with a title bar, 136 px at
    // 100 %. A single column of icons is narrower than that, so the vertical panel
    // came out with wide empty sides. Asking for the size again once the window
    // exists lets it shrink to its content; done right before positioning, so the
    // panel is centred on its icon at the width it really has.
    private void FitToContent()
    {
        LimitHeight();
        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        UpdateLayout();
    }

    /// <summary>
    /// No taller than the screen it opens on, which only a folder with a lot in it
    /// would be: past that, its list scrolls. The screen is the one under the icon,
    /// or the one the panel it opened from is on.
    /// </summary>
    private void LimitHeight()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        if (scale <= 0) scale = 1;

        int top, bottom;
        if (_parent is not null)
        {
            RECT area = WorkAreaOf(new WindowInteropHelper(Root).Handle, scale);
            top = area.Top;
            bottom = area.Bottom;
        }
        else
        {
            var (x, y) = OpeningPoint();
            TaskbarHelper.TaskbarInfo tb = TaskbarHelper.GetTaskbarAt(x, y);
            top = tb.WorkTop;
            bottom = tb.WorkBottom;
        }

        // The gap to the taskbar and a little room at the far edge.
        double room = (bottom - top) / scale - 24;
        RootBorder.MaxHeight = room > 160 ? room : double.PositiveInfinity;
    }

    // Light or dark as the app is: the user's choice in its quick bar, or Windows'
    // own "apps" mode. TBG_THEME=light|dark still forces it for testing.
    private static bool IsLightTheme() => UiPreferences.IsLight();

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private void LoadItems()
    {
        // Whatever the previous showing was still filling in, it stops here.
        _listing++;
        Root.HidePreview();
        EmptyText.Visibility = Visibility.Collapsed;
        ItemsScroll.ScrollToTop();

        if (_category.IsFolderGroup)
        {
            LoadFolder();
            return;
        }

        var items = new System.Collections.Generic.List<PopupItem>();
        if (_category.ShortcutList is not null)
        {
            foreach (var ps in _category.ShortcutList)
            {
                if (ps.IsSeparator)
                {
                    items.Add(new PopupItem { Shortcut = ps, DisplayName = (ps.name ?? "").Trim() });
                    continue;
                }

                // The saved icon only: anything that asks the app's own drive waits
                // for it, and a drive that has gone to sleep answers seconds later.
                ImageSource? icon = null;
                try
                {
                    using var cached = _category.CachedIcon(ps);
                    icon = cached.ToImageSource();
                }
                catch { }

                items.Add(new PopupItem
                {
                    Shortcut = ps,
                    Icon = icon,
                    DisplayName = ResolveName(ps),
                    // A group inside this one opens beside it, so it wears the arrow too.
                    HasChildren = ps.IsGroup,
                    ChildrenKnown = true
                });
            }
        }
        _itemCount = _category.AppCount;
        ItemsHost.ItemsSource = items;
        if (items.Count == 0)
        {
            EmptyText.Text = ItemMenu.EmptyGroup;
            EmptyText.Visibility = Visibility.Visible;
        }
        CheckAppsLater(items);
        MarkRunningLater(items);
    }

    /// <summary>
    /// Marks the programs of the panel that are open, as they are found, on a thread of
    /// its own: the panel never waits for it. Looked at once per showing, since picking
    /// something closes the panel. One thread per drive, as in <see cref="CheckAppsLater"/>.
    /// </summary>
    private void MarkRunningLater(System.Collections.Generic.List<PopupItem> items)
    {
        bool marks = Settings.settingInfo?.showRunning != false;
        if (!marks && !PreviewsWanted || items.Count == 0) return;

        var open = new Lazy<RunningPrograms>(ProgramWindow.Running);
        foreach (var drive in items.Where(i => !i.IsSeparator).GroupBy(i => DriveOf(i.Shortcut), StringComparer.OrdinalIgnoreCase))
            MarkRunning(drive.ToList(), open, marks);
    }

    private void MarkRunning(System.Collections.Generic.List<PopupItem> items, Lazy<RunningPrograms> open, bool marks)
    {
        int listing = _listing;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                foreach (var item in items)
                {
                    if (_listing != listing) return;
                    RunningState state = open.Value.Of(item.Shortcut);
                    var running = item;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_listing != listing) return;
                        running.HasWindows = state != RunningState.Closed;
                        if (marks) running.Running = state;
                    }, DispatcherPriority.Background);
                }
            }
            catch { /* no marks this time */ }
        })
        { IsBackground = true, Name = "running-programs" };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// With the panel already up, looks at each app away from it: an icon that was
    /// never saved is made and saved now, and that of an app that is no longer there
    /// goes dim. One that was only moved or renamed is followed. Each answer reaches the panel as it comes, and none of them holds it up.
    ///
    /// One thread per drive, so a drive that takes seconds to answer only delays
    /// the apps that live on it.
    /// </summary>
    private void CheckAppsLater(System.Collections.Generic.List<PopupItem> items)
    {
        var byDrive = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<(PopupItem Item, bool HasIcon)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item.IsSeparator) continue;
            string drive = DriveOf(item.Shortcut);
            if (!byDrive.TryGetValue(drive, out var list)) byDrive[drive] = list = new();
            list.Add((item, item.Icon is not null));
        }
        foreach (var work in byDrive.Values) CheckApps(work);
    }

    /// <summary>Where an app lives, as far as waiting on it goes: its drive or share.</summary>
    private static string DriveOf(ProgramShortcut ps)
    {
        if (ps.isWindowsApp || ps.IsGroup) return string.Empty;
        try { return Path.GetPathRoot(ps.FilePath) ?? string.Empty; }
        catch { return string.Empty; }
    }

    private void CheckApps(System.Collections.Generic.List<(PopupItem Item, bool HasIcon)> work)
    {
        int listing = _listing;
        Category category = _category;

        var thread = new System.Threading.Thread(() =>
        {
            var trails = new System.Collections.Generic.List<(string Was, ProgramShortcut Now)>();
            foreach (var (item, hasIcon) in work)
            {
                if (_listing != listing) break;
                ImageSource? icon = null;
                bool there = true, moved = false;
                ProgramShortcut entry = item.Shortcut.Copy();
                try
                {
                    moved = entry.Follow();
                    if (entry.NoteTrail() || moved) trails.Add((item.Shortcut.FilePath, entry));
                    if (!hasIcon)
                    {
                        using var made = category.loadImageCache(entry);
                        icon = made.ToImageSource();
                    }
                    there = moved || Category.TargetExists(entry);
                }
                catch { }
                if (icon is null && there && !moved) continue;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_listing != listing) return;
                    if (icon is not null) item.Icon = icon;
                    item.IsMissing = !there;
                    if (!moved) return;
                    (item.Shortcut.FilePath, item.Shortcut.name, item.Shortcut.Trail, item.Shortcut.Before) = (entry.FilePath, entry.name, entry.Trail, entry.Before);
                    item.DisplayName = ResolveName(entry);
                }, DispatcherPriority.Background);
            }
            if (trails.Count == 0) return;
            try { Category.SaveTrails(category.Name, trails); }
            catch { /* found out again the next time it opens */ }
        })
        { IsBackground = true, Name = "app-icons" };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Lists what is in the group's folder. The names are read here, which is quick
    /// (a fifth of a second for the whole Control Panel, measured); the icons, and
    /// which folders hold something, can take seconds between them, so they are
    /// filled in afterwards and the panel shows at once.
    /// </summary>
    private void LoadFolder()
    {
        string source = _category.FolderSource;
        var items = new System.Collections.Generic.List<PopupItem>();
        System.Collections.Generic.List<ShellEntry> entries;
        bool more;
        try { entries = ShellFolder.List(source, out more); }
        catch { entries = new(); more = false; }

        foreach (var entry in entries)
            items.Add(new PopupItem { Shortcut = ProgramShortcut.ForShellEntry(entry), DisplayName = entry.Name });

        // Past what a menu can hold, the last entry opens the folder for the rest.
        if (more)
        {
            string rest = UiPreferences.Say("See all in the folder…", "Ver todo en la carpeta…", "Показать всё в папке…", "在文件夹中查看全部…");
            items.Add(new PopupItem
            {
                Shortcut = new ProgramShortcut { FilePath = source, name = rest, ShellItem = source },
                DisplayName = rest
            });
        }

        _itemCount = items.Count;
        ItemsHost.ItemsSource = items;

        if (items.Count == 0)
        {
            EmptyText.Text = ShellFolder.IsFolder(source)
                ? UiPreferences.Say("This folder is empty.", "Esta carpeta está vacía.", "Эта папка пуста.", "此文件夹为空。")
                : UiPreferences.Say("The folder can't be found. Pick another one from the pencil.", "No se encuentra la carpeta. Elige otra desde el lápiz.", "Папка не найдена. Выберите другую, нажав на карандаш.", "找不到此文件夹。请单击铅笔图标，选择其他文件夹。");
            EmptyText.Visibility = Visibility.Visible;
            return;
        }

        FillInLater(items, PanelLayouts.Plan(_category.PanelLayout, _category.ShowLabels, _category.Width, items.Count)
            .Template.StartsWith("Tile", StringComparison.Ordinal) ? 96 : 64);
        MarkRunningLater(items);
    }

    /// <summary>
    /// Fetches each entry's icon, then looks into each folder for whether it holds
    /// anything, on a thread of its own, and hands each answer to the panel as it
    /// comes. Icons go first because every entry has one; the folders after,
    /// because one of them (Fonts) was measured taking three seconds on its own.
    /// </summary>
    private void FillInLater(System.Collections.Generic.List<PopupItem> items, int iconSize)
    {
        int listing = _listing;
        var work = new System.Collections.Generic.List<(PopupItem Item, string Name, bool Folder)>();
        foreach (var item in items)
            work.Add((item, item.Shortcut.ShellItem, item.Shortcut.IsShellFolder));

        var thread = new System.Threading.Thread(() =>
        {
            foreach (var (item, name, _) in work)
            {
                if (_listing != listing) return;
                ImageSource? icon = null;
                try
                {
                    using var bitmap = ShellFolder.Icon(name, iconSize);
                    icon = bitmap.ToImageSource();
                }
                catch { }
                if (icon is not null)
                    Dispatcher.BeginInvoke(() => { if (_listing == listing) item.Icon = icon; }, DispatcherPriority.Background);
            }

            foreach (var (item, name, folder) in work)
            {
                if (!folder) continue;
                if (_listing != listing) return;
                bool has = false;
                try { has = ShellFolder.HasChildren(name); } catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    if (_listing != listing || item.ChildrenKnown) return;
                    item.ChildrenKnown = true;
                    item.HasChildren = has;
                }, DispatcherPriority.Background);
            }
        })
        { IsBackground = true, Name = "folder-icons" };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }

    private static string ResolveName(ProgramShortcut ps)
    {
        if (!string.IsNullOrWhiteSpace(ps.name)) return ps.name;
        if (ps.isWindowsApp) return ps.FilePath;
        return ProgramShortcut.NameFor(ps.FilePath, isFolder: false);
    }

    /// <summary>
    /// Renders this window off screen so it is ready to appear instantly. Called on
    /// the warm instance before anything is asked of it.
    /// </summary>
    public void Prewarm()
    {
        Reusable = true;
        // A title nobody sees, so the process can be recognised from outside without
        // reading command lines: a flyout started by a click must not kill the warm
        // one on its way in.
        Title = PanelClick.WarmWindowTitle;
        ShowActivated = false;
        Left = OffScreen;
        Top = OffScreen;
        Show();
        UpdateLayout();
    }

    /// <summary>
    /// Turns a flyout opened the ordinary way into a warm one, so that closing it
    /// parks it off screen for the next click instead of ending the process.
    /// </summary>
    public void KeepForReuse()
    {
        Reusable = true;
        Title = PanelClick.WarmWindowTitle;
    }

    /// <summary>Parks a warm flyout off screen without unloading it.</summary>
    public void HideForReuse()
    {
        if (!Reusable) return;
        HidePreview();
        CloseChild();
        CloseMenu();
        _guard?.Stop();
        StopSlide();
        _closing = false;
        _hadFocus = false;
        _mouseWentUp = false;
        _cursorLeftAt = null;
        _anchor = null;
        _clickPosition = null;
        _buttonLookup = null;
        _desktopIcon = null;
        _iconLookup = null;
        _asking = _openedToAsk = false;
        Left = OffScreen;
        Top = OffScreen;

        // Parked, a warm flyout only waits, so what it holds is given back now and
        // paged in again the next time it shows. Low priority, so a showing already
        // queued goes first, and skipped if one did.
        Dispatcher.BeginInvoke(HandMemoryBack, DispatcherPriority.ContextIdle);
    }

    /// <summary>True while what this parked flyout holds is handed back to Windows.</summary>
    private bool _handedBack;

    private void HandMemoryBack()
    {
        if (!IsParked) return;
        TrimMemory();
        _handedBack = true;
    }

    /// <summary>
    /// How long a flyout that was woken stays ready before it hands its memory back again,
    /// if nobody asked anything of it.
    /// </summary>
    private static readonly TimeSpan AwakeTime = TimeSpan.FromMinutes(1);

    private DispatcherTimer? _awake;

    /// <summary>
    /// The cursor is on its way to the taskbar: goes through what a showing needs while
    /// still parked, so that its memory is back before the click and not during it. After
    /// hours of waiting it has to come from the disk, and that is most of what the first
    /// panel took (issue #37). Nothing of this is seen, and the focus is left alone.
    /// </summary>
    public void Wake()
    {
        if (!Reusable || !IsParked || !_handedBack) return;
        _handedBack = false;

        try
        {
            string dir = Path.Combine(Paths.ConfigPath, _category.Name ?? string.Empty);
            if (!_category.IsFolderGroup && File.Exists(Path.Combine(dir, "ObjectData.xml")))
            {
                Settings.Reload();
                _category = new Category(dir);
                LoadItems();
            }
            ApplyAppearance();
            FitToContent();
            UpdateLayout();
        }
        catch { /* the showing itself reads it all again */ }

        _awake ??= NewAwakeTimer();
        _awake.Stop();
        _awake.Start();
    }

    private DispatcherTimer NewAwakeTimer()
    {
        var timer = new DispatcherTimer { Interval = AwakeTime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_handedBack) HandMemoryBack();
        };
        return timer;
    }

    /// <summary>
    /// Compacts the heap and hands the process's pages back to Windows. They stay
    /// in memory as standby pages, so showing again brings them back cheaply, but
    /// they no longer count against this process while it only waits.
    /// </summary>
    private static void TrimMemory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); }
        catch { /* nothing to trim is no reason to fail */ }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    /// <summary>
    /// Puts an already warm flyout on screen showing <paramref name="category"/>,
    /// positioned over <paramref name="anchor"/>, or over the clicked button and with
    /// the focus when there is no anchor, which is how a click opens it. Measured
    /// at about fifty milliseconds, against roughly nine hundred to start a fresh
    /// process.
    /// </summary>
    public void ShowFor(Category category, HoverAnchor? anchor, System.Drawing.Point? origin = null, bool fromTray = false, string? desktopIcon = null)
    {
        // A slide still running from the last showing must not carry on moving the
        // panel, nor finish by putting it away. Nor does its question go on in this one.
        StopSlide();
        _asking = _openedToAsk = false;
        CloseChild();
        CloseMenu();
        _handedBack = false;

        // Still showing the group before: put away first, or that one would be seen
        // turning into this one on its way to the new place.
        if (!IsParked)
        {
            Left = OffScreen;
            Top = OffScreen;
        }

        _category = category;
        _anchor = anchor?.InOwnPixels();
        BeginClickPosition(category.Name, origin, coldStart: false, fromTray, desktopIcon);
        _closing = false;
        _hadFocus = false;
        _mouseWentUp = false;
        _cursorLeftAt = null;

        // This process can outlive many trips to the settings, and how the panel
        // comes in is read on every showing.
        Settings.Reload();

        ApplyTheme();
        LoadItems();
        ApplyAppearance();
        FitToContent();

        // Clicked: the user meant it, so the panel takes the keyboard like one
        // started from scratch does. The process that received the click handed
        // its right to the foreground over to this one on the way out.
        if (anchor is null) TakeFocus();

        // After taking the focus, which would lift the panel over the taskbar.
        // Cloaked until this group is painted: what the window holds until then is
        // the one before (issue #37).
        Point target = TargetOverTaskbar();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        bool cloaked = UnseenPaint.Cloak(hwnd, true);
        try { Arrive(target, paintFirst: cloaked); }
        finally { if (cloaked) UnseenPaint.Cloak(hwnd, false); }

        StartDismissGuard();
    }

    private void OnLoadedPosition(object sender, RoutedEventArgs e)
    {
        // A warm flyout positions itself when it is asked to show, not when it is
        // first loaded; at that point it is parked off screen with nothing to say.
        if (Reusable) return;

        // A subgroup: beside its panel, with the focus, so Escape takes the user
        // back. The panel on the taskbar keeps watch for both.
        if (_parent is not null)
        {
            FitToContent();
            PlaceBesideParent();
            TakeFocus();
            return;
        }

        FitToContent();

        // A hover-opened flyout must not steal the keyboard. The cursor only brushed
        // past the taskbar, and the user may well be typing somewhere else; yanking
        // the focus away mid-sentence would make the feature unusable. It still
        // takes the focus the moment it is clicked, which is when the user meant it.
        if (_anchor is null) TakeFocus();

        Arrive(TargetOverTaskbar());

        StartDismissGuard();
    }

    /// <summary>How long the panel takes to come in.</summary>
    private static readonly TimeSpan ArriveTime = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The same with the apps sliding up inside: the panel comes in during the first half
    /// and they are all in place by the end. A panel that is simply there does not take that half.
    /// </summary>
    private static readonly TimeSpan ArriveWithAppsTime = TimeSpan.FromMilliseconds(420);

    /// <summary>How far from their place the apps start, and how much of the time the last one waits for the first.</summary>
    private const double AppsDistance = 32, AppsSpread = 0.22;

    /// <summary>How much of the time the apps wait for a panel that is on its way.</summary>
    private const double AppsWait = 0.2;

    /// <summary>Going away is quicker, as in Windows: by then the user is done with it.</summary>
    private static readonly TimeSpan LeaveTime = TimeSpan.FromMilliseconds(175);

    /// <summary>How far a peeking panel travels, in the units the rest of the panel is laid out in.</summary>
    private const double PeekDistance = 24;

    /// <summary>The most one frame may advance a slide: two frames at 60 Hz.</summary>
    private const double LongestStepMs = 33;

    private EventHandler? _frame;

    // The user's choice, unless Windows' own "Animation effects" are off: then
    // nothing in the system moves, and neither does this.
    private static string Animation()
        => SystemParameters.ClientAreaAnimation
            ? Settings.settingInfo?.panelAnimation ?? PanelAnimation.None
            : PanelAnimation.None;

    // The same for the icons, which come in their own way whatever the panel does.
    private static string IconsAnimation()
        => SystemParameters.ClientAreaAnimation
            ? Settings.settingInfo?.iconAnimation ?? IconAnimation.None
            : IconAnimation.None;

    /// <summary>
    /// Brings the panel in to <paramref name="target"/>, in the way the user chose.
    /// An animated panel goes straight to where its slide starts: placed at the
    /// target first, a warm panel could show there for a frame before jumping back.
    ///
    /// From the taskbar: it starts fully behind the taskbar and slides out, as the
    /// Start menu does. It stays under the taskbar in the z-order until it arrives,
    /// so the taskbar covers it on the way and the screen edge hides the rest; then
    /// it goes back on top of everything.
    ///
    /// Peek: it rises a short way into place while the apps fade in. The glass
    /// itself cannot fade, since Windows will not make this kind of window see
    /// through (measured: the request is turned down), so it is there whole from
    /// the first frame.
    ///
    /// The icons can come in on their own besides, see <see cref="IconAnimation"/>: the
    /// panel comes in empty, in any of those ways or none, and then its apps slide up into
    /// place inside it, all at once or one just after another (issue #37). They leave with it.
    ///
    /// Either way the apps can be clicked from the first frame. Measured on a 1080p
    /// screen at sixty moves a second or more.
    ///
    /// With <paramref name="paintFirst"/>, for a cloaked warm panel, it is painted at the
    /// target before any of that, see <see cref="UnseenPaint"/>.
    /// </summary>
    private void Arrive(Point target, bool paintFirst = false)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        TaskbarHelper.TaskbarInfo tb = _bar;

        // Where the target is in screen pixels, at the size the panel already has.
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        int x = (int)Math.Round(target.X * scale), y = (int)Math.Round(target.Y * scale);
        RECT r = default;
        string style = PanelAnimation.None;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RECT now))
        {
            r = new RECT { Left = x, Top = y, Right = x + (now.Right - now.Left), Bottom = y + (now.Bottom - now.Top) };
            style = Animation(r, tb);
        }

        // Only with a taskbar to come out from behind of.
        bool rises = style == PanelAnimation.Rise && tb.Handle != IntPtr.Zero;
        bool moves = rises || style == PanelAnimation.Peek;

        // A peeking panel starts with its apps faded out, and is painted that way.
        ShowContent();
        if (style == PanelAnimation.Peek) ContentHost.Opacity = 0;
        string icons = hwnd != IntPtr.Zero ? IconsAnimation() : IconAnimation.None;
        var apps = icons is IconAnimation.Together or IconAnimation.InTurn ? HideApps(tb.Edge) : null;

        // At the target even when it starts somewhere else: WPF only draws the part of a
        // window that is on a screen, and behind the taskbar there is next to none.
        if (paintFirst)
        {
            Left = target.X;
            Top = target.Y;
            // The last thing drawn, so that with it in the window everything else is.
            Color mark = UnseenPaint.NextMark(_tint);
            PaintMark.Width = PaintMark.Height = 1 / scale;
            PaintMark.Background = new SolidColorBrush(mark);
            UnseenPaint.Finish(Dispatcher, hwnd, mark);
        }

        var end = new POINT { X = x, Y = y };
        double wait = moves ? AppsWait : 0, spread = icons == IconAnimation.InTurn ? AppsSpread : 0;
        TimeSpan time = apps is null ? ArriveTime : ArriveWithAppsTime * (moves ? 1 : 1 - AppsWait);
        // With apps to come after it, the panel gets there in the first half.
        Func<double, double> ease = apps is null ? EaseOut : p => EaseOut(Math.Min(1, p / 0.55));

        if (!moves)
        {
            Left = target.X;
            Top = target.Y;
            // On top of everything again: a panel that last left by sinking behind
            // the taskbar is still under it in the z-order.
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (apps is not null)
                Slide(hwnd, IntPtr.Zero, end, end, time, ease, p => MoveApps(apps, p, wait, spread), ShowContent);
            return;
        }

        if (rises)
        {
            POINT from = Tucked(r, tb);
            SetWindowPos(hwnd, tb.Handle, from.X, from.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            Slide(hwnd, tb.Handle, from, end, time, ease,
                apps is null ? null : p => MoveApps(apps, p, wait, spread),
                () =>
                {
                    ShowContent();
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                });
            return;
        }

        POINT start = Nudged(r, tb);
        SetWindowPos(hwnd, HWND_TOPMOST, start.X, start.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        Slide(hwnd, IntPtr.Zero, start, end, time, ease, p =>
        {
            ContentHost.Opacity = ease(p);
            if (apps is not null) MoveApps(apps, p, wait, spread);
        }, ShowContent);
    }

    // The apps of the panel, each out of sight and moved towards the taskbar, which is
    // where they come from. The name of the group and its buttons stay with the panel.
    private System.Collections.Generic.List<(UIElement Element, TranslateTransform Move, Vector From)> HideApps(TaskbarHelper.Edge edge)
    {
        Vector from = edge switch
        {
            TaskbarHelper.Edge.Top => new Vector(0, -AppsDistance),
            TaskbarHelper.Edge.Left => new Vector(-AppsDistance, 0),
            TaskbarHelper.Edge.Right => new Vector(AppsDistance, 0),
            _ => new Vector(0, AppsDistance),
        };
        var apps = new System.Collections.Generic.List<(UIElement, TranslateTransform, Vector)>();
        for (int i = 0; i < ItemsHost.Items.Count; i++)
        {
            if (ItemsHost.ItemContainerGenerator.ContainerFromIndex(i) is not UIElement element) continue;
            var move = new TranslateTransform(from.X, from.Y);
            element.RenderTransform = move;
            element.Opacity = 0;
            element.IsHitTestVisible = false;
            apps.Add((element, move, from));
        }
        return apps;
    }

    // Where the apps are at p, from 0 to 1, of the whole animation. They start at a given
    // point of it, once the panel is well on its way, all together or spread, each a little
    // after the one before it; however many there are, the last one arrives with the end.
    private static void MoveApps(System.Collections.Generic.List<(UIElement Element, TranslateTransform Move, Vector From)> apps, double p, double start, double spread)
    {
        double each = 1 - start - spread;
        for (int i = 0; i < apps.Count; i++)
        {
            double wait = start + (apps.Count > 1 ? spread * i / (apps.Count - 1) : 0);
            double at = Math.Clamp((p - wait) / each, 0, 1), left = 1 - EaseOut(at);
            apps[i].Move.X = apps[i].From.X * left;
            apps[i].Move.Y = apps[i].From.Y * left;
            // Out of sight while the edge of the panel would still cut its name off.
            apps[i].Element.Opacity = Math.Clamp(1 - left * 2.6, 0, 1);
            // Nor can it be clicked before it is seen: it is still where another one goes.
            apps[i].Element.IsHitTestVisible = apps[i].Element.Opacity > 0.5;
        }
    }

    // Everything in its place and in sight, whatever an animation cut short left behind.
    private void ShowContent()
    {
        ContentHost.Opacity = 1;
        for (int i = 0; i < ItemsHost.Items.Count; i++)
        {
            if (ItemsHost.ItemContainerGenerator.ContainerFromIndex(i) is not UIElement element
                || element.RenderTransform is not TranslateTransform) continue;
            element.ClearValue(RenderTransformProperty);
            element.ClearValue(OpacityProperty);
            element.ClearValue(IsHitTestVisibleProperty);
        }
    }

    /// <summary>
    /// Takes the panel out the way it came in, then runs <paramref name="then"/>.
    /// False, with nothing done, when the panel does not animate.
    /// </summary>
    private bool Leave(Action then)
    {
        if (IsParked || !IsVisible) return false;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        TaskbarHelper.TaskbarInfo tb = _bar;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT r)) return false;
        string style = Animation(r, tb);
        if (style is not (PanelAnimation.Rise or PanelAnimation.Peek)) return false;
        ShowContent();
        var now = new POINT { X = r.Left, Y = r.Top };

        if (style != PanelAnimation.Peek)
        {
            if (tb.Handle == IntPtr.Zero) return false;
            SetWindowPos(hwnd, tb.Handle, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            Slide(hwnd, tb.Handle, now, Tucked(r, tb), LeaveTime, EaseIn, null, then);
            return true;
        }

        Slide(hwnd, IntPtr.Zero, now, Nudged(r, tb), LeaveTime, EaseIn, p => ContentHost.Opacity = 1 - EaseIn(p), then);
        return true;
    }

    // Arriving slows down into place; leaving speeds up on the way out.
    private static double EaseOut(double p) => 1 - Math.Pow(1 - p, 4);
    private static double EaseIn(double p) => p * p * p;

    // How the panel comes and goes from this taskbar. Rising only works with nothing
    // past the taskbar to see it on: with another screen there, the panel would show
    // on that screen on its way up, so there it peeks instead.
    private string Animation(RECT r, TaskbarHelper.TaskbarInfo tb)
    {
        string style = Animation();
        // Beside an icon on the desktop there is nothing to come out from behind of.
        if (style == PanelAnimation.Rise && _desktopIcon is not null) return PanelAnimation.Peek;
        if (style != PanelAnimation.Rise || tb.Handle == IntPtr.Zero) return style;

        POINT tucked = Tucked(r, tb);
        var past = new RECT
        {
            Left = tucked.X, Top = tucked.Y,
            Right = tucked.X + (r.Right - r.Left), Bottom = tucked.Y + (r.Bottom - r.Top)
        };
        switch (tb.Edge)
        {
            case TaskbarHelper.Edge.Top: past.Bottom = tb.Top; break;
            case TaskbarHelper.Edge.Left: past.Right = tb.Left; break;
            case TaskbarHelper.Edge.Right: past.Left = tb.Right; break;
            default: past.Top = tb.Bottom; break;
        }
        return TaskbarHelper.ReachesAnotherScreen(r.Left, r.Top, past.Left, past.Top, past.Right, past.Bottom)
            ? PanelAnimation.Peek : style;
    }

    // Where the panel sits fully behind the taskbar: its edge on the taskbar's
    // inner edge, the rest past the screen's edge.
    private static POINT Tucked(RECT r, TaskbarHelper.TaskbarInfo tb) => tb.Edge switch
    {
        TaskbarHelper.Edge.Top => new POINT { X = r.Left, Y = tb.Bottom - (r.Bottom - r.Top) },
        TaskbarHelper.Edge.Left => new POINT { X = tb.Right - (r.Right - r.Left), Y = r.Top },
        TaskbarHelper.Edge.Right => new POINT { X = tb.Left, Y = r.Top },
        _ => new POINT { X = r.Left, Y = tb.Top },
    };

    // Where a peeking panel starts and ends: a short way towards the taskbar.
    private POINT Nudged(RECT r, TaskbarHelper.TaskbarInfo tb)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int d = (int)Math.Round(PeekDistance * (scale > 0 ? scale : 1));
        return tb.Edge switch
        {
            TaskbarHelper.Edge.Top => new POINT { X = r.Left, Y = r.Top - d },
            TaskbarHelper.Edge.Left => new POINT { X = r.Left - d, Y = r.Top },
            TaskbarHelper.Edge.Right => new POINT { X = r.Left + d, Y = r.Top },
            _ => new POINT { X = r.Left, Y = r.Top + d },
        };
    }

    // One move per frame WPF draws. The clock starts once the window is really on
    // screen, not when the slide is set up: a panel opened from cold is drawn for
    // the first time while still hidden, which was measured taking about a second,
    // and timing from before that finished the slide before anyone could see it.
    // Nor does a frame ever count for more than a short step: a panel opened from
    // cold is still busy for a moment after it appears (measured stalling 0.6 s),
    // and the slide waits that out instead of jumping to its end.
    // With no window to go under, the panel keeps its place in the z-order. The step is
    // told how much of the time has gone by, from 0 to 1.
    private void Slide(IntPtr hwnd, IntPtr under, POINT from, POINT to, TimeSpan time,
        Func<double, double> ease, Action<double>? step, Action? done)
    {
        StopSlide();
        uint flags = SWP_NOSIZE | SWP_NOACTIVATE | (under == IntPtr.Zero ? SWP_NOZORDER : 0);
        Stopwatch? clock = null;
        double elapsed = 0, last = 0;
        _frame = (_, _) =>
        {
            if (clock is null)
            {
                if (!IsWindowVisible(hwnd)) return;
                clock = Stopwatch.StartNew();
            }
            double now = clock.Elapsed.TotalMilliseconds;
            elapsed += Math.Min(now - last, LongestStepMs);
            last = now;
            double p = Math.Min(1, elapsed / time.TotalMilliseconds);
            double e = ease(p);
            int x = (int)Math.Round(from.X + (to.X - from.X) * e);
            int y = (int)Math.Round(from.Y + (to.Y - from.Y) * e);
            SetWindowPos(hwnd, under, x, y, 0, 0, flags);
            step?.Invoke(p);
            if (p < 1) return;

            StopSlide();
            done?.Invoke();
        };
        CompositionTarget.Rendering += _frame;
    }

    private void StopSlide()
    {
        if (_frame is not null) CompositionTarget.Rendering -= _frame;
        _frame = null;
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    private (int X, int Y) OpeningPoint()
    {
        if (_anchor is not null) return (_anchor.CenterX, _anchor.CenterY);
        if (_desktopIcon is { } icon) return (icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
        if (_clickPosition is not { } click) return _heldAt ?? TaskbarHelper.GetCursor();
        var point = TaskbarHelper.FromRealPixels(click.X, click.Y, click.X, click.Y);
        return (point.Left, point.Top);
    }

    /// <summary>
    /// How long the panel waits to know where its button is. The first time a process
    /// asks takes from a quarter to half a second, measured, so this can run out.
    /// </summary>
    private static readonly TimeSpan ButtonPatience = TimeSpan.FromMilliseconds(350);

    /// <summary>
    /// The button's place did not come in time, so the panel opens where the pointer was,
    /// which the mouse may have left far from the button. It goes to its button as soon
    /// as that is known; the answer used to be thrown away, and the panel stayed by the
    /// pointer (issue #37). The task ends once the answer has been dealt with.
    /// </summary>
    internal System.Threading.Tasks.Task FollowLate(System.Threading.Tasks.Task<System.Drawing.Point> lookup)
    {
        int listing = _listing;
        return lookup.ContinueWith(found => Dispatcher.InvokeAsync(() =>
        {
            // Another group by now, on its way out, or already in use with a subgroup beside it.
            if (_listing != listing || _closing || _child is not null || (Reusable && IsParked) || _clickPosition == found.Result) return;
            _clickPosition = found.Result;
            // Straight there: it already came in once.
            StopSlide();
            ShowContent();
            Point target = TargetOverTaskbar();
            Left = target.X;
            Top = target.Y;
            SetWindowPos(new WindowInteropHelper(this).Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }).Task, System.Threading.Tasks.TaskContinuationOptions.OnlyOnRanToCompletion).Unwrap();
    }

    /// <summary>
    /// Where the panel goes: against the taskbar of the screen it was opened on, above
    /// the icon it belongs to. Only worked out here; <see cref="Arrive"/> puts it there.
    /// </summary>
    private Point TargetOverTaskbar()
    {
        if (_desktopIcon is not null) return TargetBesideIcon();

        // Most of the lookup overlaps layout. An unresponsive shell must never
        // prevent opening, and later resizing must keep the same anchor.
        if (_buttonLookup is { } lookup)
        {
            if (lookup.Wait(ButtonPatience)) _clickPosition = lookup.Result;
            else FollowLate(lookup);
            _buttonLookup = null;
        }

        var (cursorX, cursorY) = _openedAt = OpeningPoint();

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        TaskbarHelper.TaskbarInfo tb = _bar = TaskbarHelper.GetTaskbarAt(cursorX, cursorY);

        const double gap = 8;
        double w = ActualWidth, h = ActualHeight;
        double left, top;

        switch (tb.Edge)
        {
            case TaskbarHelper.Edge.Top:
                top = tb.Bottom / scale + gap;
                left = cursorX / scale - w / 2;
                break;
            case TaskbarHelper.Edge.Left:
                left = tb.Right / scale + gap;
                top = cursorY / scale - h / 2;
                break;
            case TaskbarHelper.Edge.Right:
                left = tb.Left / scale - w - gap;
                top = cursorY / scale - h / 2;
                break;
            default: // Bottom
                top = tb.Top / scale - h - gap;
                left = cursorX / scale - w / 2;
                break;
        }

        // On that same screen: SystemParameters.WorkArea is always the main one's, and
        // holding the panel to it is what sent it to the corner of the wrong screen.
        left = Math.Max(tb.WorkLeft / scale + 4, Math.Min(left, tb.WorkRight / scale - w - 4));
        top = Math.Max(tb.WorkTop / scale + 4, Math.Min(top, tb.WorkBottom / scale - h - 4));

        return new Point(left, top);
    }

    /// <summary>Where the panel goes when the group was opened from its icon on the desktop.</summary>
    private Point TargetBesideIcon()
    {
        if (_iconLookup is { } lookup)
        {
            if (lookup.Wait(ButtonPatience) && lookup.Result is { } found) _desktopIcon = InOwnPixels(found);
            _iconLookup = null;
        }

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        _openedAt = OpeningPoint();
        var tb = TaskbarHelper.GetTaskbarAt(_openedAt.X, _openedAt.Y);
        var size = new System.Drawing.Size((int)Math.Ceiling(ActualWidth * scale), (int)Math.Ceiling(ActualHeight * scale));
        var (at, from) = IconPlace.Beside(_desktopIcon!.Value, size,
            System.Drawing.Rectangle.FromLTRB(tb.WorkLeft, tb.WorkTop, tb.WorkRight, tb.WorkBottom), (int)Math.Round(4 * scale));

        // No taskbar to go by: only the side it comes in from.
        _bar = new TaskbarHelper.TaskbarInfo
        {
            Edge = from, WorkLeft = tb.WorkLeft, WorkTop = tb.WorkTop, WorkRight = tb.WorkRight, WorkBottom = tb.WorkBottom
        };
        return new Point(at.X / scale, at.Y / scale);
    }

    private static System.Drawing.Rectangle InOwnPixels(System.Drawing.Rectangle real)
    {
        var (left, top, right, bottom) = TaskbarHelper.FromRealPixels(real.Left, real.Top, real.Right, real.Bottom);
        return System.Drawing.Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>
    /// Puts a subgroup beside the panel it was opened from, with its first app level
    /// with the icon that opened it, as a submenu sits: to the right, or to the left
    /// where the screen runs out. A panel that is a single row along the taskbar has
    /// no side to spare, so there it opens over the row, away from the taskbar.
    /// Worked out in screen pixels, which is what the panel's real position is in
    /// even while it is still sliding in.
    /// </summary>
    private void PlaceBesideParent()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        IntPtr parentHwnd = new WindowInteropHelper(_parent!).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(parentHwnd, out RECT p) || !GetWindowRect(hwnd, out RECT me)) return;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        int gap = (int)Math.Round(4 * scale);
        int w = me.Right - me.Left, h = me.Bottom - me.Top;

        // The icon that was clicked; the whole panel if it is no longer there.
        RECT icon = p;
        try
        {
            if (_source is not null && PresentationSource.FromVisual(_source) is not null)
            {
                Point a = _source.PointToScreen(new Point(0, 0));
                Point b = _source.PointToScreen(new Point(_source.ActualWidth, _source.ActualHeight));
                icon = new RECT { Left = (int)a.X, Top = (int)a.Y, Right = (int)b.X, Bottom = (int)b.Y };
            }
        }
        catch { /* measured from the panel instead */ }

        RECT area = WorkAreaOf(parentHwnd, scale);
        TaskbarHelper.TaskbarInfo tb = Root._bar;
        int x, y;
        if (PanelLayouts.IsRow(_parent!._category.PanelLayout) && Root._desktopIcon is not null)
        {
            // Away from the icon there is no taskbar to keep off: below, if it fits.
            x = (icon.Left + icon.Right) / 2 - w / 2;
            y = p.Bottom + gap + h <= area.Bottom ? p.Bottom + gap : p.Top - h - gap;
        }
        else if (PanelLayouts.IsRow(_parent!._category.PanelLayout)
            && (tb.Edge == TaskbarHelper.Edge.Bottom || tb.Edge == TaskbarHelper.Edge.Top))
        {
            x = (icon.Left + icon.Right) / 2 - w / 2;
            y = tb.Edge == TaskbarHelper.Edge.Top ? p.Bottom + gap : p.Top - h - gap;
        }
        else
        {
            x = p.Right + gap;
            if (x + w > area.Right) x = p.Left - gap - w;

            // The header, when it is on top, sits above the icon, not level with it.
            double inset = 0;
            try { inset = ItemsHost.TransformToAncestor(this).Transform(new Point(0, 0)).Y; }
            catch { }
            y = icon.Top - (int)Math.Round(inset * scale);
        }

        // On screen, and no nearer the taskbar than the panel itself, so the two
        // line up along it.
        int edge = (int)Math.Round(4 * scale);
        int lowest = area.Bottom - edge, highest = area.Top + edge;
        if (tb.Edge == TaskbarHelper.Edge.Bottom) lowest = Math.Min(lowest, p.Bottom);
        if (tb.Edge == TaskbarHelper.Edge.Top) highest = Math.Max(highest, p.Top);
        x = Math.Max(area.Left + edge, Math.Min(x, area.Right - w - edge));
        y = Math.Max(highest, Math.Min(y, lowest - h));
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // The work area of the screen a window is on, in screen pixels.
    private static RECT WorkAreaOf(IntPtr hwnd, double scale)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)) return info.rcWork;

        var area = SystemParameters.WorkArea;
        return new RECT
        {
            Left = (int)(area.Left * scale), Top = (int)(area.Top * scale),
            Right = (int)(area.Right * scale), Bottom = (int)(area.Bottom * scale)
        };
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>For tests, which must not take the keyboard from whoever runs them.</summary>
    internal bool LeavesFocusAlone;

    // Activate() alone is not enough. Windows only lets the process that already
    // owns the foreground hand it to someone else, and a flyout launched from a
    // pinned shortcut does not always inherit that right, so Activate() silently
    // does nothing. Attaching our input queue to the thread that does own the
    // foreground makes Windows treat us as that same thread and accept the swap.
    private void TakeFocus()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || LeavesFocusAlone) return;

        Activate();
        if (GetForegroundWindow() == hwnd) return;

        uint theirs = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint ours = GetCurrentThreadId();
        bool attached = theirs != 0 && theirs != ours && AttachThreadInput(ours, theirs, true);
        try
        {
            SetForegroundWindow(hwnd);
            Activate();
        }
        finally
        {
            if (attached) AttachThreadInput(ours, theirs, false);
        }
    }

    // The flyout used to close on Deactivated alone, which never fires if the
    // window never got the focus in the first place. When that happened the panel
    // stayed pinned on top of everything (it is Topmost) and the only way out was
    // launching something from it. This poll is the safety net:
    //
    //  * once we have held the focus, losing the foreground closes us, even if the
    //    Deactivated event gets lost;
    //  * if we never got it, we cannot see clicks going elsewhere, so we watch the
    //    mouse buttons directly and close on the first press outside our bounds.
    //
    // It never closes the flyout on its own, so a focus we could not take just
    // degrades to "click anywhere to dismiss" instead of a stuck window.
    //
    // A flyout opened by hover has a third way out. It deliberately holds no focus,
    // so neither of the above would ever fire, and waiting for a click to dismiss
    // something the user opened without clicking is the wrong bargain: it closes
    // once the cursor has been away from both the panel and its icon for a moment.
    private void StartDismissGuard()
    {
        // A reused flyout would otherwise stack a fresh timer on every showing, and
        // the old ones keep firing against state that has moved on.
        _guard?.Stop();
        HidePreview();

        _guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _guard.Tick += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Parked off screen: nothing to dismiss, and the checks below would read
            // a position that means nothing.
            if (Reusable && Left <= OffScreen / 2) { _guard?.Stop(); return; }

            // A right-click menu is open. It reaches outside the panel, so a click
            // on it, or the cursor resting on it, would read as leaving.
            foreach (var w in Family())
            {
                if (w._menuOpen) return;
                if (w._asking && !w.OwnMenuOpen) { w.EndQuestion(); return; }
                if (!w.OwnMenuOpen) continue;
                // Once it closes, the click that closed it is not one to close the panel too.
                _mouseWentUp = false;
                _cursorLeftAt = null;
                return;
            }

            WatchPreviews();

            // A subgroup open beside the panel counts as the panel itself.
            if (InFamily(GetForegroundWindow())) { _hadFocus = true; _cursorLeftAt = null; return; }
            if (_hadFocus && !AwaitsItsClick()) { NoteTaskbarPress(); CloseOnce(); return; }

            bool pressed = ButtonDown(VK_LBUTTON) || ButtonDown(VK_RBUTTON);

            if (pressed)
            {
                // The click that opened the flyout can still be down when we get
                // here, and it landed on the taskbar, which is outside us. Wait for
                // the mouse to come up once so we never dismiss on the press that
                // opened us.
                // Nor on a click on its own button; a right one asks for the taskbar's menu.
                if (!_mouseWentUp || CursorIsOverFamily(0)) return;
                if (!ButtonDown(VK_RBUTTON) && AwaitsItsClick()) return;
                NoteTaskbarPress();
                CloseOnce();
                return;
            }

            _mouseWentUp = true;

            if (_anchor is null) return;

            if (CursorIsInHoverZone()) { _cursorLeftAt = null; return; }
            _cursorLeftAt ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _cursorLeftAt >= HoverGrace) CloseOnce();
        };
        _guard.Start();
    }

    /// <summary>
    /// For tests only: a mouse for the panel to go by, so that nobody's own is moved to
    /// try what the panel does when it is pressed on its button.
    /// </summary>
    internal static Func<(int X, int Y, bool Left, bool Right, bool OnTaskbar)>? MouseForTests { get; set; }

    private static bool MouseAt(out POINT p)
    {
        if (MouseForTests is null) return GetCursorPos(out p);
        var mouse = MouseForTests();
        p = new POINT { X = mouse.X, Y = mouse.Y };
        return true;
    }

    private static bool ButtonDown(int button)
        => MouseForTests is null ? (GetAsyncKeyState(button) & 0x8000) != 0
            : button == VK_LBUTTON ? MouseForTests().Left : MouseForTests().Right;

    private static bool MouseOnTaskbar() => MouseForTests?.Invoke().OnTaskbar ?? ClickToggle.CursorOnTaskbar();

    // Over the panel, a subgroup open beside it or a preview, give or take margin pixels.
    private bool CursorIsOverFamily(int margin)
    {
        // Cannot tell where the cursor is: assume it is still here. Erring the other
        // way would close the flyout under the user's hand.
        if (!MouseAt(out POINT p)) return true;
        foreach (var w in Family())
        {
            // Both are physical screen pixels, so they compare without DPI scaling.
            if (!GetWindowRect(new WindowInteropHelper(w).Handle, out RECT r)) return true;
            if (p.X >= r.Left - margin && p.X < r.Right + margin
                && p.Y >= r.Top - margin && p.Y < r.Bottom + margin) return true;
        }
        return CursorIsOverPreview(p, margin);
    }

    // The panel and the icon that opened it count as one region, with slack around
    // both: the panel sits a few pixels clear of the taskbar, and without the slack
    // that gap would read as "the cursor left" every time it travelled between them.
    private bool CursorIsInHoverZone()
    {
        if (_anchor is not null && MouseAt(out POINT p) && _anchor.Contains(p.X, p.Y, HoverMargin)) return true;
        return CursorIsOverFamily(HoverMargin);
    }

    private void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        _guard?.Stop();
        Root.HidePreview();
        CloseChild();
        CloseMenu();

        // A subgroup leaves the cascade at once, and without a slide: a submenu
        // just goes.
        if (_parent is not null)
        {
            if (_parent._child == this) _parent._child = null;
            _source?.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
            FinishClosing();
            return;
        }

        if (Leave(FinishClosing)) return;
        FinishClosing();
    }

    private void CloseChild()
    {
        var child = _child;
        _child = null;
        child?.CloseOnce();
    }

    /// <summary>
    /// Opens the group <paramref name="ps"/> points to beside this panel, as a
    /// submenu, and keeps this one open (issue #5). Clicking the same group again
    /// closes it, and another one takes its place. False if the group cannot be
    /// read, which leaves it to a panel of its own, as before.
    /// </summary>
    private bool OpenSubgroup(FrameworkElement source, ProgramShortcut ps)
    {
        if (_child is not null && ReferenceEquals(_child._sourceShortcut, ps))
        {
            CloseChild();
            return true;
        }

        string dir = Path.Combine(Paths.ConfigPath, ps.GroupName);
        if (!File.Exists(Path.Combine(dir, "ObjectData.xml"))) return false;
        Category group;
        try { group = new Category(dir); }
        catch { return false; }

        OpenBeside(source, ps, group);
        return true;
    }

    /// <summary>
    /// What a click on an entry of a folder group does (issue #9). A folder that
    /// holds something opens beside the panel, like a submenu; anything else,
    /// files and the Control Panel pages that only call themselves folders, opens
    /// the way a double-click in File Explorer would. Whether a folder holds
    /// anything may not be known yet, and finding out can take seconds, so then
    /// it is looked into on the spot, off the UI thread, and acted on after.
    /// </summary>
    private void OpenShellEntry(FrameworkElement source, PopupItem item)
    {
        ProgramShortcut ps = item.Shortcut;
        if (_child is not null && ReferenceEquals(_child._sourceShortcut, ps))
        {
            CloseChild();
            return;
        }

        if (!ps.IsShellFolder || (item.ChildrenKnown && !item.HasChildren))
        {
            Launch(ps);
            Root.CloseOnce();
            return;
        }

        if (item.ChildrenKnown)
        {
            OpenFolderBeside(source, item);
            return;
        }

        if (_looking) return;
        _looking = true;
        source.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "FlyoutPressBrush");
        int listing = _listing;
        var thread = new System.Threading.Thread(() =>
        {
            bool has = false;
            try { has = ShellFolder.HasChildren(ps.ShellItem); } catch { }
            Dispatcher.BeginInvoke(() =>
            {
                _looking = false;
                source.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
                if (_listing != listing || _closing) return;
                item.ChildrenKnown = true;
                item.HasChildren = has;
                if (has)
                {
                    OpenFolderBeside(source, item);
                }
                else
                {
                    Launch(ps);
                    Root.CloseOnce();
                }
            });
        })
        { IsBackground = true, Name = "folder-look" };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }

    /// <summary>A click is already waiting on a folder to be looked into.</summary>
    private bool _looking;

    private void OpenFolderBeside(FrameworkElement source, PopupItem item)
        => OpenBeside(source, item.Shortcut,
            Category.ForFolder(item.DisplayName, item.Shortcut.ShellItem, Root._category));

    /// <summary>
    /// Opens <paramref name="group"/> beside this panel as a submenu, in place of
    /// any other one open there, with the entry that opened it lit up.
    /// </summary>
    private void OpenBeside(FrameworkElement source, ProgramShortcut ps, Category group)
    {
        CloseChild();
        Root.HidePreview();

        var child = new PopupWindow(group)
        {
            _parent = this,
            _source = source,
            _sourceShortcut = ps,
            // Owned, so it always stays over the panel it came from.
            Owner = this,
            // Laid out off screen and moved into place once it knows its size, so
            // it never flashes up wherever Windows would have put it.
            Left = OffScreen,
            Top = OffScreen
        };
        _child = child;
        // The icon it came from stays lit while it is open, as a menu item does.
        source.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "FlyoutHoverBrush");
        child.Show();
    }

    private void FinishClosing()
    {
        // Kept warm: park it off screen instead of closing, so the next showing is
        // the fifty milliseconds it takes to swap the contents rather than the near
        // second it takes to start a process and paint a window for the first time.
        if (Reusable)
        {
            HideForReuse();
            return;
        }

        // A command from the right-click menu can leave a window of this process
        // behind, owned by this panel: the Properties sheet, a delete confirmation.
        // Closing the panel would close those too, so it is hidden instead and
        // closes once they are gone.
        // A subgroup only waits for what its own menu opened.
        if (ShellContextMenu.CommandRan && (_parent is null || _ranCommand))
        {
            Hide();
            ShellContextMenu.CloseWhenDone(this);
            return;
        }

        Close();
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // In a subgroup, Escape steps back to the panel it came from, as in a menu.
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            var parent = _parent;
            CloseOnce();
            parent?.TakeFocus();
            return;
        }

        // The menu key, or Shift+F10, on the focused app: the keyboard's right-click.
        bool menuKey = e.Key == System.Windows.Input.Key.Apps
            || (e.SystemKey == System.Windows.Input.Key.F10
                && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift);
        if (!menuKey || System.Windows.Input.Keyboard.FocusedElement is not FrameworkElement fe
            || fe.DataContext is not PopupItem item) return;

        e.Handled = true;
        Point corner = fe.PointToScreen(new Point(0, fe.ActualHeight));
        ShowItemMenu(item, (int)corner.X, (int)corner.Y, byKeyboard: true);
    }

    private void Item_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement fe || fe.DataContext is not PopupItem item) return;

        e.Handled = true;
        if (!GetCursorPos(out POINT p)) return;
        ShowItemMenu(item, p.X, p.Y);
    }

    /// <summary>
    /// A right click on the panel itself, past its entries, of a group showing a
    /// folder: the folder's own menu, as on its icon in File Explorer (issue #20).
    /// The Recycle Bin's has "Empty Recycle Bin" already, and gets "Restore all
    /// items" too, which File Explorer has only on its bar.
    /// </summary>
    private void Background_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.Handled || !_category.IsFolderGroup) return;

        e.Handled = true;
        if (!GetCursorPos(out POINT p)) return;

        string folder = _category.FolderSource;
        System.Collections.Generic.List<(string Text, Action Run)>? extra = null;
        if (RecycleBin.Is(folder))
            extra = new() { (RecycleBinText.RestoreAll, () => RecycleBin.RestoreAll(IntPtr.Zero, RecycleBinText.RestoreAllQuestion, RecycleBinText.Title)) };
        if (!ItemMenu.Wanted) { ShowMenu(folder, p.X, p.Y, extra); return; }

        var lines = new System.Collections.Generic.List<ItemMenu.Line?>
        { new(ItemMenu.OpenGlyph, ItemMenu.OpenFolder, () => { ShellFolder.Open(folder); Root.CloseOnce(); }) };
        if (extra is not null)
            foreach (var (text, run) in extra)
                lines.Add(new(ItemMenu.RestoreGlyph, text, () => { run(); Root.CloseOnce(); }));
        lines.Add(null);
        lines.Add(new(ItemMenu.MoreGlyph, ItemMenu.More, () => ShowMenu(folder, p.X, p.Y, extra)));
        ShowOwnMenu(lines, p.X, p.Y, byKeyboard: false);
    }

    /// <summary>
    /// The app's own right-click menu, as File Explorer or the Start menu shows it, or
    /// the short modern one when that is what the user picked. A command picked from it
    /// counts as using the panel, which then closes.
    /// </summary>
    private void ShowItemMenu(PopupItem item, int x, int y, bool byKeyboard = false)
    {
        ProgramShortcut entry = item.Shortcut;
        if (item.IsMissing)
        {
            LookAgain(item, () => ShowItemMenu(item, x, y, byKeyboard), () => ShowMissingMenu(item, x, y, byKeyboard));
            return;
        }
        string? name = ShellContextMenu.ParsingName(entry);
        if (name is null) return;
        if (!ItemMenu.Wanted) { ShowMenu(name, x, y, null); return; }

        var (program, file) = ProgramPlace.Of(entry);
        var lines = new System.Collections.Generic.List<ItemMenu.Line?>
        { new(ItemMenu.OpenGlyph, ItemMenu.Open, () => { Launch(entry); Root.CloseOnce(); }) };
        if (program is not null)
            lines.Add(new(ItemMenu.AdminGlyph, ItemMenu.RunAsAdmin, () =>
            {
                Launch(new ProgramShortcut
                {
                    FilePath = program, name = entry.name, Arguments = entry.Arguments,
                    StartIn = entry.StartIn, OpensAs = entry.OpensAs, RunAsAdmin = true
                });
                Root.CloseOnce();
            }));
        if (file is not null)
            lines.Add(new(ItemMenu.FolderGlyph, ItemMenu.FileLocation, () => { ProgramPlace.Show(file); Root.CloseOnce(); }));
        lines.Add(null);
        lines.Add(new(ItemMenu.MoreGlyph, ItemMenu.More, () => ShowMenu(name, x, y, null)));
        ShowOwnMenu(lines, x, y, byKeyboard);
    }

    /// <summary>
    /// Looks for an app that was gone when it is about to matter: its drive may have been
    /// plugged in since. A share that is off takes some twenty seconds to say so, and it is
    /// taken for gone long before that; if it does turn up, it is no longer dim.
    /// </summary>
    private async void LookAgain(PopupItem item, Action there, Action gone)
    {
        int listing = _listing;
        ProgramShortcut entry = item.Shortcut.Copy();
        var answer = new System.Threading.Tasks.TaskCompletionSource<bool>();
        var thread = new System.Threading.Thread(() =>
        {
            bool found = false;
            try { found = Category.TargetExists(entry); } catch { }
            answer.SetResult(found);
        })
        { IsBackground = true, Name = "look-again" };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();

        bool back = await System.Threading.Tasks.Task.WhenAny(answer.Task, System.Threading.Tasks.Task.Delay(400)) == answer.Task && await answer.Task;
        if (_listing != listing || _closing || IsParked) return;
        if (!back) gone();
        if (!await answer.Task || _listing != listing) return;
        item.IsMissing = false;
        if (back) there();
    }

    // Windows has no menu for what is not there, so it is this one whichever the user picked.
    private void ShowMissingMenu(PopupItem item, int x, int y, bool byKeyboard)
        => ShowOwnMenu(
        [
            new("", ItemMenu.NotFound(item.DisplayName), null),
            new(ItemMenu.RemoveGlyph, ItemMenu.RemoveFromGroup, () =>
            {
                int at = _category.ShortcutList.IndexOf(item.Shortcut);
                if (at < 0 || !Changed(() => _category.RemoveAndSave(item.Shortcut), x, y)) return;
                // Its drive may only be unplugged, so there is a way back, in the same place.
                ShowOwnMenu(
                [
                    new("", ItemMenu.Removed(item.DisplayName), null),
                    new(ItemMenu.RestoreGlyph, ItemMenu.Undo, () => Changed(() => _category.PutBackAndSave(item.Shortcut, at), x, y))
                ], x, y, byKeyboard);
            })
        ], x, y, byKeyboard);

    // Changes the group and shows it as it is now, or says that it could not be saved.
    private bool Changed(Action change, int x, int y)
    {
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowOwnMenu([new("", ItemMenu.NotSaved, null)], x, y, byKeyboard: false);
            return false;
        }
        ShowAgainInPlace();
        return true;
    }

    private System.Windows.Controls.ContextMenu? _menu;

    /// <summary>
    /// Whether the modern menu is up. Asked of the menu itself: WPF was seen not to say
    /// when one had closed, and a panel waiting for that would never go away.
    /// </summary>
    private bool OwnMenuOpen => _menu is { IsOpen: true };

    // The modern menu at a point of the screen, in its pixels. What was picked runs once
    // the menu is out of the way: "Show more options" puts another one in its place.
    private void ShowOwnMenu(System.Collections.Generic.List<ItemMenu.Line?> lines, int x, int y, bool byKeyboard)
    {
        if (_menuOpen || OwnMenuOpen) return;
        Root.HidePreview();
        TakeFocus();

        System.Windows.Controls.ContextMenu? menu = null;
        menu = ItemMenu.Build(this, lines, _darkMenus, run =>
        {
            menu!.IsOpen = false;
            Dispatcher.BeginInvoke(run, DispatcherPriority.Background);
        });
        Point at = PointFromScreen(new Point(x, y));
        menu.PlacementTarget = this;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint;
        // The room its shadow takes, so the corner of the menu itself is at the point.
        menu.HorizontalOffset = at.X - 16;
        menu.VerticalOffset = at.Y - 8;
        if (byKeyboard) LightFirstLine(menu);
        _menu = menu;
        menu.IsOpen = true;
    }

    // Opened with the keyboard, the first line is lit, as in Windows' own menus.
    private static void LightFirstLine(System.Windows.Controls.ContextMenu menu)
        => menu.Opened += (_, _) => System.Linq.Enumerable.FirstOrDefault(
            System.Linq.Enumerable.OfType<System.Windows.Controls.MenuItem>(menu.Items), line => line.IsEnabled)?.Focus();

    // The panel is going to show something else, or nothing: its menu goes with it.
    private void CloseMenu()
    {
        if (_menu is { } menu) menu.IsOpen = false;
        _menu = null;
    }

    private void ShowMenu(string name, int x, int y, System.Collections.Generic.IReadOnlyList<(string Text, Action Run)>? extra)
    {
        if (_menuOpen || OwnMenuOpen) return;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        Root.HidePreview();

        // A menu that is not in front can need two clicks to go away.
        TakeFocus();

        bool ran;
        _menuOpen = true;
        try { ran = ShellContextMenu.Show(hwnd, name, x, y, _darkMenus, extra); }
        finally { _menuOpen = false; }

        if (ran) { _ranCommand = true; Root.CloseOnce(); return; }

        // Dismissed: the panel stays, and the click that dismissed the menu, which
        // may have landed outside it, is not taken as a click to dismiss it too.
        Root._mouseWentUp = false;
        Root._cursorLeftAt = null;
    }

    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool join);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    // Files, shortcuts and folders dropped on the panel join its group. With
    // open-on-hover, a file dragged from the desktop can rest on the group's
    // taskbar icon until the panel comes up and be let go on it, without opening
    // the editor at all. The panel is not dismissed meanwhile: the button that
    // holds the drag was already down when it opened, which the guard waits out.
    // A folder group shows what is in its folder and holds no list to add to, so
    // nothing dropped on it would have anywhere to go.
    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop) && !IsParked && !_category.IsFolderGroup;
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        MarkDropTarget(files);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        MarkDropTarget(false);
        e.Handled = true;
        if (_category.IsFolderGroup || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        try
        {
            if (_category.AddAndSave(paths) == 0) return;
        }
        catch
        {
            return; // a group that cannot be written keeps what it had
        }

        ShowAgainInPlace();
    }

    /// <summary>
    /// With what the group has now: the layout may gain a column or a row, or lose one,
    /// which would leave a subgroup open beside it out of place.
    /// </summary>
    private void ShowAgainInPlace()
    {
        CloseChild();
        LoadItems();
        ApplyAppearance();
        FitToContent();
        if (_parent is not null) { PlaceBesideParent(); return; }
        Point target = TargetOverTaskbar();
        Left = target.X;
        Top = target.Y;
    }

    // The border lights up while something that can be dropped is over the panel.
    private void MarkDropTarget(bool on)
    {
        if (on) RootBorder.BorderBrush = (Brush)Resources["FlyoutTextBrush"];
        else RootBorder.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "FlyoutBorderBrush");
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is PopupItem item)
        {
            // Something in the folder a group shows: a folder of it opens beside
            // the panel, anything else as File Explorer would open it.
            if (item.Shortcut.IsShellItem) { OpenShellEntry(fe, item); return; }
            // Not there any more: it says so, and stays open for the answer.
            if (item.IsMissing)
            {
                Point corner = fe.PointToScreen(new Point(0, fe.ActualHeight));
                LookAgain(item, () => Item_Click(sender, e), () => ShowMissingMenu(item, (int)corner.X, (int)corner.Y, byKeyboard: false));
                return;
            }
            // A group inside this one opens beside it, and this panel stays.
            if (item.Shortcut.IsGroup && OpenSubgroup(fe, item.Shortcut)) return;
            Launch(item.Shortcut);
        }
        Root.CloseOnce();
    }

    internal static void Launch(ProgramShortcut ps)
    {
        // A line in the panel: there is nothing to click.
        if (ps.IsSeparator) return;

        try
        {
            if (ps.IsShellItem)
            {
                Launches.Opened(ps.name, ShellFolder.Open(ps.ShellItem));
            }
            else if (ps.IsGroup)
            {
                // A group inside a group, from "Open all" or one that could not
                // open beside the panel: start another flyout for it, which closes
                // this one on its way in, as any newly opened flyout does.
                var sub = new ProcessStartInfo(Environment.ProcessPath ?? Paths.BackgroundApplication)
                {
                    UseShellExecute = false
                };
                sub.ArgumentList.Add(ps.GroupName);
                Process.Start(sub);
            }
            else if (ps.isWindowsApp)
            {
                // Picked from the app list. A desktop app with options of its own, such as
                // arguments or an administrator start, goes through its Start menu
                // shortcut, which takes them; Store apps have none and, like any app
                // without options, open through Windows as the Start menu does.
                string? desktop = ps.HasStartOptions ? AppCatalog.DesktopLaunchPath(ps.FilePath) : null;
                if (desktop is not null)
                {
                    Launches.Start(ProgramStart.For(desktop, ps));
                }
                else
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{ps.FilePath}")
                    {
                        UseShellExecute = true
                    });
                    Launches.Opened(ps.FilePath);
                }
            }
            else
            {
                ps.Follow();
                Launches.Start(ProgramStart.For(ps.FilePath, ps));
            }
        }
        catch
        {
            // Launch failures shouldn't crash the flyout. What Windows said is in the
            // trace, see LaunchTrace.
        }
    }

    private static readonly LaunchTrace Launches = new();
}
