using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using TaskbarGroups.Background;
using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Background.Models;
using TaskbarGroups.Core;
using Xunit;

// Issue #37: opening one group after another showed the icons of the one before
// for a moment, because the panel came in before the new ones were painted.
//
// This opens two groups in turn, one with red icons and one with blue ones, in the
// real panel, and looks at what is in its window at the moment it would be shown.
// The window is cloaked by the test for as long as it lives, so nothing is ever
// seen on the screen of whoever runs this, and it never takes the focus.
public class LeftoverIconsTests
{
    private const int Enough = 200;

    private sealed record Shot(string Animation, string Group, int Own, int Other, bool Settled = false);

    // Where the panel was, across the screen, around a button that answered late.
    private sealed record Late(int Button, int ByThePointer, int After, int ClosedMeanwhile);

    // What a panel opened by hover did as its button was clicked, step by step: whether
    // it was on screen, and how many times it had moved since it opened.
    private sealed record Step(string After, bool OnScreen, int Moves);

    // A process can hold one WPF application, so the panel is driven once and all the
    // tests read what came of it.
    private static readonly Lazy<(List<Shot> Shown, Late Late, List<Step> Clicked)> Panel = new(Drive);

    // Issue #47: a click on the button of a panel open by hover closed it and opened it again.
    [Theory]
    [InlineData("pressed", true)]
    [InlineData("clicked", true)]
    [InlineData("clicked, and the mouse gone", true)]       // it is a clicked panel now: it waits
    [InlineData("clicked again", false)]                    // and a second click closes it (issue #17)
    [InlineData("pressed, never clicked, mouse gone", false)]
    [InlineData("right click", false)]                      // that one asks for the taskbar's menu
    [InlineData("pressed on another button", false)]
    public void AClickOnTheButtonOfAPanelOpenByHoverLeavesItWhereItIs(string after, bool onScreen)
    {
        Step step = Assert.Single(Panel.Value.Clicked, s => s.After == after);
        Assert.Equal(onScreen, step.OnScreen);
        if (onScreen) Assert.Equal(0, step.Moves);
    }

    // Issue #48: each time the mouse stopped again on the icon of the group already open,
    // the panel went away and came back.
    [Theory]
    [InlineData("hovered again", true)]
    [InlineData("clicked, then hovered again", true)]
    [InlineData("and the mouse gone", true)]                // still the clicked panel it was
    public void HoveringTheGroupAlreadyOpenLeavesItsPanelAlone(string after, bool onScreen)
    {
        Step step = Assert.Single(Panel.Value.Clicked, s => s.After == after);
        Assert.Equal(onScreen, step.OnScreen);
        Assert.Equal(0, step.Moves);
    }

    [Fact] // Dropping a file on it works its place out again: by its button, not by the mouse.
    public void APanelLeftOpenByAClickStillKnowsItsButton()
        => Assert.InRange(Assert.Single(Panel.Value.Clicked, s => s.After == "clicked, how far from its button").Moves, 0, 2);

    // Issue #37: the app's own right-click menu. It reaches outside the panel, so the panel
    // waits while it is up; and one that has closed must not leave the panel waiting.
    [Theory]
    [InlineData("its menu open, and the mouse gone", true)]
    [InlineData("a press on that menu", true)]
    [InlineData("the menu closed, and the mouse gone", false)]
    [InlineData("a line of the menu picked", false)]
    [InlineData("asked whether to open so many, and the mouse gone", true)]
    [InlineData("and told not to", true)]
    [InlineData("opened only to ask, and told not to", false)]
    public void ThePanelStaysForAsLongAsItsOwnMenuIsOpen(string after, bool onScreen)
        => Assert.Equal(onScreen, Assert.Single(Panel.Value.Clicked, s => s.After == after).OnScreen);

    [Fact]
    public void TheModernMenuOffersWhatMakesSenseForTheEntry()
    {
        Assert.Equal(new[] { ItemMenu.Open, ItemMenu.FileLocation, "", ItemMenu.More }, _document);
        Assert.Equal(new[] { ItemMenu.Open, ItemMenu.RunAsAdmin, ItemMenu.FileLocation, "", ItemMenu.More }, _program);
    }

    [Fact] // Nine programs, none of them open: "Open all" starts nothing before it is told to.
    public void OpeningSoManyAtOnceIsAskedFirst()
    {
        _ = Panel.Value;
        Assert.Equal(new[] { ItemMenu.OpenSoMany(9), ItemMenu.Open, ItemMenu.Cancel }, _question);
    }

    private static string[] _document = [], _program = [], _question = [];

    // The windows of an open app come out beside the panel when the mouse rests on it.
    // That preview is part of the panel: going to it must not close what it came from.
    [Theory]
    [InlineData("passing over an open app", null)]
    [InlineData("resting on it", "First: 1, 2")]
    [InlineData("resting on one that is closed", null)]
    [InlineData("crossing another open app on the way to the preview", "First: 1, 2")]
    [InlineData("on the preview for a while", "First: 1, 2")]
    [InlineData("a press on the preview", "First: 1, 2")]
    [InlineData("resting on the other open app", "Second: 3")]
    [InlineData("one of the two windows closed", "First: 1")]
    [InlineData("both closed", null)]
    [InlineData("the panel gone", null)]
    [InlineData("switched off", null)]
    public void ThePreviewOfAnOpenAppComesAndGoesWithTheMouse(string after, string preview)
    {
        var step = Assert.Single(Previews(), s => s.After == after);
        Assert.Equal(preview, step.Preview);
        Assert.Equal(after != "the panel gone", step.Panel);
    }

    [Fact]
    public void ThePreviewNeverCoversThePanel() => Assert.False(_covered);

    private static List<(string After, string Preview, bool Panel)> Previews() { _ = Panel.Value; return _previews; }
    private static readonly List<(string After, string Preview, bool Panel)> _previews = new();
    private static bool _covered;

    private static async Task RestOnApps(PopupWindow panel, HoverAnchor button)
    {
        const string first = @"C:\Apps\First.exe", second = @"C:\Apps\Second.exe";
        var open = new List<IntPtr> { 1, 2, 3 };
        ProgramWindow.Running = () => new RunningPrograms(new RunningPrograms.Window[] { new(first, "", false, 1), new(first, "", true, 2), new(second, "", false, 3) });
        ProgramWindow.IsThere = open.Contains;
        bool unseen = true;
        PreviewWindow.Made = hwnd =>
        {
            int on = 1;
            unseen &= !IsWindowVisible(hwnd) && DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref on, sizeof(int)) == 0;
        };
        var mouse = (X: button.CenterX, Y: button.CenterY, Left: false, Right: false, OnTaskbar: true);
        PopupWindow.MouseForTests = () => mouse;
        void Go(int x, int y) => mouse = (x, y, false, false, false);
        void GoToApp(int i)
        {
            var app = (System.Windows.FrameworkElement)((System.Windows.Controls.ItemsControl)panel.FindName("ItemsHost")).ItemContainerGenerator.ContainerFromIndex(i);
            var at = app.PointToScreen(new System.Windows.Point(app.ActualWidth / 2, app.ActualHeight / 2));
            Go((int)at.X, (int)at.Y);
        }
        PreviewWindow Shown() => Own(panel, "_preview") is PreviewWindow { IsVisible: true } preview ? preview : null;
        void GoToPreview() { var at = Shown().Place; Go((at.Left + at.Right) / 2, (at.Top + at.Bottom) / 2); }
        async Task Then(string after, int wait)
        {
            await Task.Delay(wait);
            string says = null;
            if (Shown() is { } preview)
            {
                Assert.True(unseen, "the preview would have been seen");
                GetWindowRect(Handle(panel), out RECT p);
                _covered |= preview.Place.Meets(new PreviewPlace.Box(p.Left, p.Top, p.Right, p.Bottom));
                var cards = (IEnumerable<PreviewCard>)((System.Windows.Controls.ItemsControl)preview.FindName("Cards")).ItemsSource;
                says = ((PopupItem)Own(panel, "_previewOf")).DisplayName + ": " + string.Join(", ", cards.Select(c => c.Window));
            }
            _previews.Add((after, says, !panel.IsParked));
        }
        // Until the app has been looked up and its preview is there, however busy the PC is.
        Task Out() => Until(() => Shown() is not null);
        async Task Open()
        {
            panel.HideForReuse();
            mouse = (button.CenterX, button.CenterY, false, false, true);
            App.ShowGroup(panel, "Open", button);
            await Until(() => ((IEnumerable<PopupItem>)((System.Windows.Controls.ItemsControl)panel.FindName("ItemsHost")).ItemsSource).Count(i => i.HasWindows) == 2);
        }

        try
        {
            await Open();
            GoToApp(0);
            await Then("passing over an open app", 200);
            await Out();
            await Then("resting on it", 50);
            GoToApp(1);
            await Task.Delay(150);
            GoToPreview();
            await Then("crossing another open app on the way to the preview", 700);
            await Then("on the preview for a while", 1100);
            mouse = mouse with { Left = true };
            await Then("a press on the preview", 200);
            mouse = mouse with { Left = false };
            GoToApp(1);
            await Until(() => Shown() is not null && ((PopupItem)Own(panel, "_previewOf")).DisplayName == "Second");
            await Then("resting on the other open app", 700);
            GoToApp(2);
            await Then("resting on one that is closed", 700);
            GoToApp(0);
            await Out();
            open.Remove(2);
            await Then("one of the two windows closed", 250);
            open.Remove(1);
            await Then("both closed", 250);

            open.AddRange(new IntPtr[] { 1, 2 });
            await Open();
            GoToApp(0);
            await Out();
            Go(button.CenterX, button.CenterY - 900);
            await Then("the panel gone", 1200);

            Animate(PanelAnimation.None, previews: false);
            panel.HideForReuse();
            mouse = (button.CenterX, button.CenterY, false, false, true);
            App.ShowGroup(panel, "Open", button);
            await Task.Delay(250);
            GoToApp(0);
            await Then("switched off", 900);
        }
        finally
        {
            Animate(PanelAnimation.None);
            PreviewWindow.Made = null;
            PopupWindow.MouseForTests = null;
            ProgramWindow.Running = RunningPrograms.Now;
            ProgramWindow.IsThere = RunningPrograms.HasButton;
            panel.HideForReuse();
        }
    }

    // Issue #37: the first panel after hours of waiting took close to a second, bringing
    // back from the disk what the parked panel had handed over. It does that before the
    // click now, as the cursor gets near the taskbar.
    [Fact]
    public void AWokenPanelHasItsMemoryBackAndStaysOutOfSight()
    {
        _ = Panel.Value;
        Assert.True(_awakeMb - _asleepMb > 8, $"{_asleepMb} MB asleep, {_awakeMb} MB awake");
        Assert.True(_wokeParked);
        Assert.True(_asleepAgainMb < _awakeMb, $"{_awakeMb} MB awake, {_asleepAgainMb} MB once it was not needed");
    }

    private static long _asleepMb, _awakeMb, _asleepAgainMb;
    private static bool _wokeParked;

    private static async Task WakeIt(PopupWindow panel)
    {
        static long Held() { using var me = System.Diagnostics.Process.GetCurrentProcess(); return me.WorkingSet64 >> 20; }
        async Task Idle() => await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);

        await Idle();
        _asleepMb = Held();
        panel.Wake();
        await Idle();
        _awakeMb = Held();
        _wokeParked = panel.IsParked;
        typeof(PopupWindow).GetMethod("HandMemoryBack", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(panel, null);
        _asleepAgainMb = Held();
    }

    [Fact] // The same group can have a button on the taskbar of each screen.
    public void HoveringItOnAnotherButtonTakesThePanelThere()
        => Assert.True(Assert.Single(Panel.Value.Clicked, s => s.After == "hovered on its other button") is { OnScreen: true, Moves: > 0 });

    [Fact]
    public void AClickOnAnotherGroupStillShowsThatOne()
        => Assert.True(Assert.Single(Panel.Value.Clicked, s => s.After == "Blue clicked over Red").OnScreen);

    [Fact]
    public void APanelIsNeverShownWithTheIconsOfTheGroupBefore()
    {
        var shown = Panel.Value.Shown;
        // Six groups in a row, seen as each comes in and once it is there, in every mix of animations.
        Assert.Equal(6 * 2 * PanelAnimation.All.Length * IconAnimation.All.Length, shown.Count);
        Assert.All(shown.Where(s => !s.Settled),
            s => Assert.True(s.Other == 0, $"{s} came in with the icons of the group before"));
        // The animated ones start with no icons in sight, faded out or behind the taskbar.
        Assert.All(shown.Where(s => s.Settled || s.Animation == PanelAnimation.None),
            s => Assert.True(s.Own > Enough, $"{s} was left without its own icons"));
    }

    // Issue #37: the place of the button came later than the panel waits for it, and
    // the panel stayed where a quick move had taken the mouse.
    [Fact]
    public void APanelOpenedByThePointerGoesToItsButtonOnceThatIsKnown()
    {
        Late late = Panel.Value.Late;
        Assert.True(Math.Abs(late.ByThePointer - late.Button) > 100, $"{late} opened by its button already");
        Assert.True(Math.Abs(late.After - late.Button) <= 2, $"{late} did not go to its button");
        Assert.True(late.ClosedMeanwhile < -10000, $"{late} came back after it was closed");
    }

    private static (List<Shot>, Late, List<Step>) Drive()
    {
        string home = AppContext.BaseDirectory.TrimEnd('\\');
        // Apart from the panel of whoever runs this.
        Environment.SetEnvironmentVariable("TBGF_CHANNEL", Channel);
        Animate(PanelAnimation.None);
        Assert.StartsWith(home, Paths.ConfigPath);
        MakeGroup("Red", Color.Red, apps: 4);
        MakeGroup("Blue", Color.Blue, apps: 4);
        MakeGroup("Wide", Color.Blue, apps: 6);
        MakeGroup("Many", Color.Red, apps: 0, Enumerable.Range(1, 9).Select(i => $@"C:\Apps\App{i}.exe").ToArray());
        MakeGroup("Open", Color.Red, apps: 1, @"C:\Apps\First.exe", @"C:\Apps\Second.exe");

        var shown = new List<Shot>();
        var clicked = new List<Step>();
        Exception failure = null;
        Late late = null;
        var ui = new Thread(() => { try { late = OpenInTurn(shown, clicked); } catch (Exception ex) { failure = ex; } });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromMinutes(5)), "The panel never finished opening.");
        Assert.Null(failure);
        Assert.NotNull(late);
        return (shown, late, clicked);
    }

    [Fact] // Without it the panel only guesses when its icons are painted.
    public void ThisWpfCanSayWhenItIsDoneDrawing() => Assert.True(UnseenPaint.CanTell);

    private static Late OpenInTurn(List<Shot> shown, List<Step> clicked)
    {
        Late late = null;
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => throw new InvalidOperationException("panel", e.Exception);
        app.Startup += async (_, _) =>
        {
            var panel = new PopupWindow(Read("Red")) { LeavesFocusAlone = true };
            panel.SourceInitialized += (_, _) =>
            {
                int on = 1;
                DwmSetWindowAttribute(Handle(panel), DWMWA_CLOAK, ref on, sizeof(int));
            };
            panel.Prewarm();
            panel.Title = "TaskbarGroupsFluent.Tests";
            panel.HideForReuse();

            IntPtr hwnd = Handle(panel);
            DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int hidden, sizeof(int));
            if (hidden == 0) { app.Shutdown(); return; }

            string animation = "", group = "";
            UnseenPaint.Cloak = (_, on) =>
            {
                if (!on) Note(settled: false);
                return true;
            };
            void Note(bool settled)
            {
                var (red, blue) = Look(hwnd);
                shown.Add(group == "Red" ? new Shot(animation, group, red, blue, settled)
                                         : new Shot(animation, group, blue, red, settled));
            }

            GetWindowRect(FindWindow("Shell_TrayWnd", null), out RECT bar);
            var button = new HoverAnchor(bar.Left + 600, bar.Top, bar.Left + 644, bar.Bottom);
            // Every way the panel comes in, with every way its icons do.
            foreach (string style in PanelAnimation.All)
            foreach (string icons in IconAnimation.All)
            {
                animation = icons == IconAnimation.None ? style : style + "+" + icons;
                Animate(style, icons: icons);
                foreach (string next in new[] { "Red", "Blue", "Red", "Wide", "Red", "Blue" })
                {
                    panel.ShowFor(Read(group = next), button);
                    KeepOpen(panel);
                    // The moment it has arrived, with its last frame drawn: its icons are there by then.
                    await Until(() => !Moving(panel));
                    UnseenPaint.Finish(panel.Dispatcher);
                    Note(settled: true);
                    // Every other one goes straight from one group to the next.
                    if (next == "Red") continue;
                    panel.HideForReuse();
                    // Parked, it gives its memory back as soon as it has nothing else to do.
                    await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);
                }
            }
            panel.HideForReuse();
            await WakeIt(panel);

            UnseenPaint.Cloak = (_, _) => true;
            Animate(PanelAnimation.None);
            int middle = (bar.Top + bar.Bottom) / 2;
            var place = new Point(bar.Left + 900, middle);
            int Across() { GetWindowRect(hwnd, out RECT r); return (r.Left + r.Right) / 2; }
            void OpenByThePointer()
            {
                panel.ShowFor(Read("Red"), null, new Point(bar.Left + 500, middle), fromTray: true);
                KeepOpen(panel);
            }

            OpenByThePointer();
            var answer = new TaskCompletionSource<Point>();
            Task followed = panel.FollowLate(answer.Task);
            int before = Across();
            answer.SetResult(place);
            await followed;
            int after = Across();
            panel.HideForReuse();

            OpenByThePointer();
            answer = new TaskCompletionSource<Point>();
            followed = panel.FollowLate(answer.Task);
            panel.HideForReuse();
            answer.SetResult(place);
            await followed;
            late = new Late(place.X, before, after, Across());

            await OpenFromTheDesktop(panel);
            await WearLooks(panel, button);
            await SayTheirNames(panel, button);
            await ClickOnIt(panel, button, clicked);
            await RestOnApps(panel, button);
            app.Shutdown();
        };
        app.Run();
        return late;
    }

    [Fact]
    public void AGroupOnTheDesktopOpensBesideItsIcon()
    {
        _ = Panel.Value;
        Assert.InRange(_besideIcon.X, 1, 10);
        Assert.InRange(_besideIcon.Y, -1, 1);
        // Explorer did not say where: beside the pointer, which is on the icon.
        Assert.InRange(_besidePointer.X, 30, 60);
        Assert.InRange(_besidePointer.Y, -60, -30);
    }

    [Fact] // As a second click on its button does: the first press closes it, and what that opens is not shown.
    public void OpeningItAgainFromTheDesktopClosesIt() => Assert.Equal((true, true), (_closedByThePress, _sameClick));

    private const string Channel = ".PanelTests";
    private static Point _besideIcon, _besidePointer;
    private static bool _closedByThePress, _sameClick;

    private static async Task OpenFromTheDesktop(PopupWindow panel)
    {
        const string link = @"C:\Users\me\Desktop\Red.lnk";
        var icon = new Rectangle(300, 300, 96, 120);
        var mouse = (X: 340, Y: 350, Left: false, Right: false, OnTaskbar: false);
        PopupWindow.MouseForTests = () => mouse;
        async Task<Point> Open()
        {
            App.ShowGroup(panel, "Red", null, new Point(mouse.X, mouse.Y), desktopIcon: link);
            await Task.Delay(250);
            GetWindowRect(Handle(panel), out RECT r);
            return new Point(r.Left, r.Top);
        }
        try
        {
            DesktopIcons.Ask = _ => null;
            Point at = await Open();
            var pointer = TaskbarHelper.FromRealPixels(mouse.X, mouse.Y, mouse.X, mouse.Y);
            _besidePointer = new Point(at.X - pointer.Left, at.Y - pointer.Top);
            panel.HideForReuse();

            DesktopIcons.Ask = asked => asked == link ? icon : null;
            at = await Open();
            var place = TaskbarHelper.FromRealPixels(icon.Left, icon.Top, icon.Right, icon.Bottom);
            _besideIcon = new Point(at.X - place.Right, at.Y - place.Top);

            mouse = mouse with { Left = true };
            await Until(() => panel.IsParked);
            _closedByThePress = panel.IsParked;
            // What the launch reads: the note is there, for this group. Where the cursor was is the real one.
            string note = (string)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\TaskbarGroupsFluent.ClosedByClick" + Channel, "", null);
            _sameClick = note?.EndsWith("|Red") == true;
            ClickToggle.JustClosed("Red", () => null);
        }
        finally
        {
            DesktopIcons.Ask = DesktopIcons.AskExplorer;
            PopupWindow.MouseForTests = null;
            panel.HideForReuse();
        }
    }

    [Fact] // The same warm panel, from one look to another and back.
    public void ThePanelIsPaintedInTheLookOfItsGroup()
    {
        _ = Panel.Value;
        Assert.Equal(new[] { "glass", "solid", "accent", "glass", "solid" }, _looks.Select(l => l.Look));
        Assert.All(_looks, l => Assert.InRange(l.Red, Enough, int.MaxValue));
        foreach (var (look, seen, _) in _looks)
        {
            Color wanted = PanelLooks.Colours(look, UiPreferences.IsLight()).Back;
            if (look == PanelLooks.Glass) Assert.NotEqual(PanelLooks.Colours(PanelLooks.Accent, false).Back.ToArgb(), seen.ToArgb());
            else Assert.Equal((look, wanted.ToArgb()), (look, seen.ToArgb()));
        }
    }

    [Fact] // One of "Open all" left without an answer closed the next panel as soon as it was up.
    public void TheQuestionOfAGroupDoesNotGoOnInTheNext()
    {
        _ = Panel.Value;
        Assert.False(_stillAsking);
    }

    private static bool _stillAsking = true;

    private static readonly List<(string Look, Color Seen, int Red)> _looks = new();

    private static async Task WearLooks(PopupWindow panel, HoverAnchor button)
    {
        var asking = new[] { "_asking", "_openedToAsk" }.Select(name => typeof(PopupWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)).ToList();
        asking.ForEach(f => f.SetValue(panel, true));
        panel.ShowFor(Read("Red"), button);
        _stillAsking = asking.Any(f => (bool)f.GetValue(panel));
        panel.HideForReuse();

        foreach (string look in new[] { PanelLooks.Glass, PanelLooks.Solid, PanelLooks.Accent, PanelLooks.Glass, PanelLooks.Solid })
        {
            Category group = Read("Red");
            group.PanelLook = look;
            panel.ShowFor(group, button);
            KeepOpen(panel);
            await Until(() => !panel.IsParked && !Moving(panel));
            await Task.Delay(100);
            using (Bitmap shot = Shoot(Handle(panel)))
                _looks.Add((look, shot.GetPixel(shot.Width / 2, shot.Height - 5), Look(Handle(panel)).Red));
            panel.HideForReuse();
        }
    }

    [Fact] // Somebody who hears the panel instead of seeing it: a button without a name is just "button".
    public void EveryButtonOfThePanelSaysItsName()
    {
        _ = Panel.Value;
        Assert.Contains("App 0", _names);
        Assert.Contains(UiPreferences.Say("Edit group", "Editar grupo", "Изменить группу", "编辑分组"), _names);
        Assert.DoesNotContain("", _names);
    }

    [Fact] // It came out in one line across the screen, and white on a dark panel.
    public void ALongTitleIsReadInSeveralLinesAndInThePanelsColours()
    {
        _ = Panel.Value;
        Assert.InRange(_tip.Width, 200, 341);
        Assert.True(_tip.Height > 40, $"{_tip.Height} is a single line");
        Assert.Equal(_tipShouldBe, _tipIs);
    }

    private static List<string> _names = new();
    private static System.Windows.Size _tip;
    private static System.Windows.Media.Color _tipIs, _tipShouldBe;

    private static async Task SayTheirNames(PopupWindow panel, HoverAnchor button)
    {
        static IEnumerable<T> Inside<T>(System.Windows.DependencyObject of) where T : System.Windows.DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(of); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(of, i);
                if (child is T one) yield return one;
                foreach (T more in Inside<T>(child)) yield return more;
            }
        }
        panel.ShowFor(Read("Red"), button);
        KeepOpen(panel);
        await Until(() => !panel.IsParked && !Moving(panel));
        var buttons = Inside<System.Windows.Controls.Button>(panel).ToList();
        _names = buttons.Select(b => System.Windows.Automation.AutomationProperties.GetName(b) ?? "").ToList();

        // Never seen: with no opacity, in a window that lets through what is behind.
        var tip = new System.Windows.Controls.ToolTip { Content = string.Join(" ", Enumerable.Repeat("A very long title", 12)), PlacementTarget = buttons[0], Opacity = 0 };
        tip.IsOpen = true;
        await Until(() => tip.ActualWidth > 0);
        _tip = new(tip.ActualWidth, tip.ActualHeight);
        _tipIs = Inside<System.Windows.Controls.Border>(tip).Select(b => b.Background).OfType<System.Windows.Media.SolidColorBrush>().First().Color;
        _tipShouldBe = ((System.Windows.Media.SolidColorBrush)panel.Resources["FlyoutTipBrush"]).Color;
        tip.IsOpen = false;
        panel.HideForReuse();
    }

    // With a mouse of its own, so nobody's is moved. The panel looks at it every 50 ms.
    private static async Task ClickOnIt(PopupWindow panel, HoverAnchor button, List<Step> steps)
    {
        var on = (X: button.CenterX, Y: button.CenterY, Left: false, Right: false, OnTaskbar: true);
        var other = (X: button.CenterX + 200, Y: button.CenterY, Left: false, Right: false, OnTaskbar: true);
        var away = (X: button.CenterX, Y: button.CenterY - 900, Left: false, Right: false, OnTaskbar: false);
        var mouse = on;
        PopupWindow.MouseForTests = () => mouse;
        int moves = 0;
        panel.LocationChanged += (_, _) => moves++;

        async Task Hover()
        {
            panel.HideForReuse();
            mouse = on;
            App.ShowGroup(panel, "Red", button);
            await Task.Delay(250);
            moves = 0;
        }
        void Click(string group) => App.ShowGroup(panel, group, null, new Point(mouse.X, mouse.Y));
        async Task Then(string after, int wait = 250)
        {
            await Task.Delay(wait);
            steps.Add(new Step(after, !panel.IsParked, moves));
        }

        async Task OwnMenu()
        {
            // Cloaked as its window is made, before it is shown.
            bool hidden = true;
            ItemMenu.Built = built => System.Windows.PresentationSource.AddSourceChangedHandler(built, (_, e) =>
            {
                if (e.NewSource is not HwndSource source) return;
                int cloak = 1;
                hidden &= !IsWindowVisible(source.Handle) && DwmSetWindowAttribute(source.Handle, DWMWA_CLOAK, ref cloak, sizeof(int)) == 0;
            });
            Animate(PanelAnimation.None, ProgramMenu.Modern);
            System.Windows.Controls.ContextMenu Open(ProgramShortcut entry)
            {
                typeof(PopupWindow).GetMethod("ShowItemMenu", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(panel, new object[] { new PopupItem { Shortcut = entry }, button.CenterX, button.CenterY - 200, false });
                Assert.True(hidden, "the menu would have been seen");
                return (System.Windows.Controls.ContextMenu)Own(panel, "_menu");
            }
            string[] Says(System.Windows.Controls.ContextMenu menu)
                => menu.Items.Cast<object>().Select(l => (l as System.Windows.Controls.MenuItem)?.Header as string ?? "").ToArray();

            await Hover();
            ProgramShortcut document = Read("Red").ShortcutList[0];
            var menu = Open(new ProgramShortcut { FilePath = Environment.ProcessPath, name = "Program" });
            _program = Says(menu);
            menu.IsOpen = false;

            await Hover();
            menu = Open(document);
            _document = Says(menu);
            mouse = away;
            await Then("its menu open, and the mouse gone", 1100);
            mouse = away with { Left = true };
            await Then("a press on that menu");
            mouse = away;
            menu.IsOpen = false;
            await Then("the menu closed, and the mouse gone", 1100);

            await Hover();
            bool ran = false;
            menu = ItemMenu.Build(panel, new ItemMenu.Line[] { new("", "x", () => { ran = true; panel.HideForReuse(); }) }, true, run => run());
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(
                (System.Windows.Controls.MenuItem)menu.Items[0])).Invoke();
            await Then("a line of the menu picked");
            Assert.True(ran);

            await Hover();
            App.ShowGroup(panel, "Many", button);
            ProgramWindow.Running = () => new RunningPrograms(Array.Empty<RunningPrograms.Window>());
            typeof(PopupWindow).GetMethod("OpenAll_Click", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(panel, new object[] { null, null });
            ProgramWindow.Running = RunningPrograms.Now;
            Assert.True(hidden, "the question would have been seen");
            menu = (System.Windows.Controls.ContextMenu)Own(panel, "_menu");
            _question = Says(menu);
            mouse = away;
            await Then("asked whether to open so many, and the mouse gone", 1100);
            mouse = on;
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(
                (System.Windows.Controls.MenuItem)menu.Items[2])).Invoke();
            await Until(() => !menu.IsOpen);
            await Then("and told not to");

            // From the menu of its icon: the panel only came to ask.
            panel.OnlyAskToOpen(new OpenAll(Read("Many").ShortcutList, new RunningPrograms(Array.Empty<RunningPrograms.Window>())));
            await Until(() => ((System.Windows.Controls.ContextMenu)Own(panel, "_menu")).IsOpen);
            ((System.Windows.Controls.ContextMenu)Own(panel, "_menu")).IsOpen = false;
            await Then("opened only to ask, and told not to");
            Animate(PanelAnimation.None);
        }

        try
        {
            await Hover();
            mouse = on with { Left = true };
            await Then("pressed");
            mouse = on;
            Click("Red");
            await Then("clicked");
            mouse = away;
            await Then("clicked, and the mouse gone", 1100);
            mouse = on;
            await Task.Delay(150);
            mouse = on with { Left = true };
            await Then("clicked again");

            await Hover();
            mouse = on with { Left = true };
            await Task.Delay(150);
            mouse = away;
            await Then("pressed, never clicked, mouse gone", 1100);

            await Hover();
            mouse = on with { Right = true };
            await Then("right click");

            await Hover();
            mouse = other with { Left = true };
            await Then("pressed on another button");

            await Hover();
            mouse = other;
            Click("Blue");
            await Then("Blue clicked over Red", 100);

            // As a button told by its icon comes: a few pixels from where it was before.
            HoverAnchor again = button with { Left = button.Left + 3, Right = button.Right + 3 };
            await Hover();
            App.ShowGroup(panel, "Red", again);
            await Then("hovered again");
            Click("Red");
            var place = ((int X, int Y))typeof(PopupWindow).GetMethod("OpeningPoint", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(panel, null);
            steps.Add(new Step("clicked, how far from its button", true, Math.Abs(place.X - again.InOwnPixels().CenterX)));
            App.ShowGroup(panel, "Red", again);
            await Then("clicked, then hovered again");
            mouse = away;
            await Then("and the mouse gone", 1100);

            await Hover();
            mouse = other;
            App.ShowGroup(panel, "Red", button with { Left = button.Left + 200, Right = button.Right + 200 });
            await Then("hovered on its other button", 100);

            await OwnMenu();
        }
        finally
        {
            ItemMenu.Built = null;
            PopupWindow.MouseForTests = null;
            panel.HideForReuse();
        }
    }

    // Waits for what is being looked at and not for a while, which on a busy PC is
    // never the right one. A wait for something that never comes ends in a failure.
    private static async Task Until(Func<bool> there)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!there())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("The panel never arrived.");
            await Task.Delay(15);
        }
    }

    // Opened with the mouse somewhere else, or with somebody at work on this PC, the
    // panel puts itself away in a moment, as it should, and there would be nothing to look at.
    private static void KeepOpen(PopupWindow panel) => ((System.Windows.Threading.DispatcherTimer)Own(panel, "_guard")).Stop();

    private static bool Moving(PopupWindow panel) => Own(panel, "_frame") is not null;

    private static object Own(PopupWindow panel, string field)
        => typeof(PopupWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);

    private static Category Read(string group) => new(Path.Combine(Paths.ConfigPath, group));

    private static IntPtr Handle(System.Windows.Window w) => new WindowInteropHelper(w).Handle;

    // A settings file next to the program is the portable mode: groups and settings
    // then live here too, and nobody's own are read or written.
    private static void Animate(string style, string menu = ProgramMenu.Windows, string icons = IconAnimation.None, bool previews = true)
        => File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "Settings.xml"),
            $"<?xml version=\"1.0\"?><Setting><portableMode>true</portableMode><panelAnimation>{style}</panelAnimation><iconAnimation>{icons}</iconAnimation><programMenu>{menu}</programMenu><windowPreviews>{(previews ? "true" : "false")}</windowPreviews></Setting>");

    private static void MakeGroup(string name, Color color, int apps, params string[] programs)
    {
        string dir = Path.Combine(Paths.ConfigPath, name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);

        var group = new Category { Name = name, Width = 6, ShortcutList = new() };
        foreach (string program in programs)
            group.ShortcutList.Add(new ProgramShortcut { FilePath = program, name = Path.GetFileNameWithoutExtension(program) });
        for (int i = 0; i < apps; i++)
        {
            string target = Path.Combine(dir, $"app{i}.txt");
            File.WriteAllText(target, "");
            group.ShortcutList.Add(new ProgramShortcut { FilePath = target, name = "App " + i });
        }
        using (var icon = new Bitmap(256, 256)) group.CreateConfig(icon);

        Category saved = Read(name);
        MethodInfo where = typeof(Category).GetMethod("generateCachePath",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var app in saved.ShortcutList)
        {
            string png = (string)where.Invoke(saved, new object[] { app });
            Directory.CreateDirectory(Path.GetDirectoryName(png));
            using var icon = new Bitmap(96, 96);
            using (Graphics g = Graphics.FromImage(icon)) g.Clear(color);
            icon.Save(png);
        }
    }

    // What is in the window, as Windows has it.
    private static Bitmap Shoot(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out RECT r);
        var shot = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(shot);
        IntPtr dc = g.GetHdc();
        PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT);
        g.ReleaseHdc(dc);
        return shot;
    }

    // How much red and how much blue there is in it.
    private static unsafe (int Red, int Blue) Look(IntPtr hwnd)
    {
        using Bitmap shot = Shoot(hwnd);
        int w = shot.Width, h = shot.Height, red = 0, blue = 0;
        BitmapData bits = shot.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, shot.PixelFormat);
        for (int y = 0; y < h; y += 2)
        {
            uint* line = (uint*)(bits.Scan0 + y * bits.Stride);
            for (int x = 0; x < w; x += 2)
            {
                Color c = Color.FromArgb((int)line[x]);
                if (c.R > 180 && c.G < 90 && c.B < 90) red++;
                if (c.B > 180 && c.G < 90 && c.R < 90) blue++;
            }
        }
        shot.UnlockBits(bits);
        return (red, blue);
    }

    private const int DWMWA_CLOAK = 13, DWMWA_CLOAKED = 14;
    private const uint PW_RENDERFULLCONTENT = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
