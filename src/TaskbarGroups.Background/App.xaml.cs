using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Background.Models;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background;

/// <summary>
/// Background client. Launched (by a pinned taskbar shortcut) with the group name
/// as its argument; shows that group's flyout above the taskbar. A click that
/// finds a warm flyout never gets here, see <see cref="Program"/>. One that does
/// keeps its flyout loaded after it closes, unless something else is already
/// keeping one warm, so the next click is a hand-off rather than a cold start.
/// </summary>
public partial class App : Application
{
    /// <summary>Milliseconds since Windows created this process.</summary>
    private static double SinceStart()
    {
        try { return (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds; }
        catch { return 0; }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // No theme to apply: the flyout paints itself from IsLightTheme(), and the
        // WPF-UI dictionaries it used to need are gone.

        if (e.Args.Length == 0)
        {
            Shutdown();
            return;
        }

        // Started to sit ready rather than to show anything: load, paint off screen,
        // and wait to be told which group to put up. Everything slow is paid for
        // now, while the cursor is only heading towards the taskbar.
        if (Array.Exists(e.Args, a => a.Equals("--warm", StringComparison.OrdinalIgnoreCase)))
        {
            RunWarm(keep: Array.Exists(e.Args, a => a.Equals(KeepArgument, StringComparison.OrdinalIgnoreCase)));
            return;
        }

        // "Edit group" and the app itself from a pinned group's right-click menu, in
        // the Store package. There the flyout's alias is the only way in from outside
        // (the Store allows one alias per app), so the menu comes here and the request
        // is handed on to the main app, which this process can start by its real path.
        if (Array.Exists(e.Args, a => a.Equals("--edit", StringComparison.OrdinalIgnoreCase)
                                   || a.Equals(GroupJumpList.OpenAppArgument, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var psi = new ProcessStartInfo(Paths.MainApplication) { UseShellExecute = false };
                foreach (string a in e.Args) psi.ArgumentList.Add(a);
                Process.Start(psi);
            }
            catch { /* nothing to open the editor with; leave quietly */ }
            Shutdown();
            return;
        }

        // The pinned shortcut passes the group name unquoted, so a name with
        // spaces arrives split across several args. Rejoin to rebuild it, keeping
        // any "--" switch (the hover watcher adds one) out of the name.
        var words = new List<string>();
        HoverAnchor? anchor = null;
        int dwellMs = 0;
        bool openAll = false;
        foreach (string arg in e.Args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal)) { words.Add(arg); continue; }
            if (arg.Equals("--open-all", StringComparison.OrdinalIgnoreCase)) { openAll = true; continue; }
            anchor ??= HoverAnchor.Parse(arg);
            if (arg.StartsWith("--dwell=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(arg["--dwell=".Length..], out int d)) dwellMs = d;
        }

        string groupName = string.Join(" ", words);
        string groupDir = Path.Combine(Paths.ConfigPath, groupName);

        if (!File.Exists(Path.Combine(groupDir, "ObjectData.xml")))
        {
            Shutdown();
            return;
        }

        Category category;
        try
        {
            category = new Category(groupDir);
        }
        catch
        {
            Shutdown();
            return;
        }

        // "Open all" from the pinned group's right-click menu: open everything, as the
        // panel's button does, and leave without showing a panel at all. Unless it is so
        // much that it has to be asked, and then the panel is what asks.
        OpenAll? toAsk = openAll ? PopupWindow.OpenWholeGroup(category) : null;
        if (openAll && toAsk is null)
        {
            Shutdown();
            return;
        }

        // Only once we know we have a flyout to show, so a bad group name never
        // dismisses the one already on screen.
        CloseOtherFlyouts();

        var w = new PopupWindow(category, anchor, Program.Click?.Origin, Program.Click?.FromTray ?? false, Program.Click?.DesktopIcon);

        // The watcher starts us before the dwell is up so that loading and waiting
        // happen at the same time; whatever is left of the wait is seen out here.
        // Loading almost always takes longer, so this usually sleeps for nothing.
        // The shortest wait leaves nothing to see out, and the check below is needed all
        // the same: loading takes longer than it takes to move the cursor away.
        if (anchor is not null)
        {
            int left = dwellMs - (int)SinceStart();
            if (left > 0) System.Threading.Thread.Sleep(Math.Min(left, dwellMs));

            // The cursor moved on while we were loading, so this panel is no longer
            // wanted. Leaving without showing anything is the whole point of being
            // allowed to start early.
            // Checked against the taskbar rather than the icon. The icon rectangle
            // comes from the watcher's cache and can be a moment stale, and a panel
            // that refuses to appear is far more annoying than one that appears and
            // dismisses itself. Off the taskbar entirely, though, is unambiguous.
            if (!Helpers.TaskbarHelper.CursorOnTaskbar())
            {
                Shutdown();
                return;
            }
        }

        w.Show();
        if (toAsk is not null) w.OnlyAskToOpen(toAsk);

        // Issue #17: how long this click took, noted once the panel is painted.
        // Issue #20: and why no loaded panel took it, with whether the program
        // that keeps one loaded was running. Written down on another thread: the panel is
        // in use by then, and must not stop for a file (issue #37).
        if (anchor is null && Program.Click is { } click)
            w.ContentRendered += (_, _) =>
            {
                double took = click.Age;
                ThreadPool.QueueUserWorkItem(_ => OpenTimes.Note("cold", click.StartMs, took,
                    $"why={click.Why} watcher={(HoverService.IsRunning() ? "on" : "off")}"));
            };

        // A click from cold pays for loading everything, and the next one should
        // not. Looked at once the panel is up, so the check is never part of the wait.
        if (anchor is null)
            Dispatcher.BeginInvoke(() => StayWarm(w), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// How long a flyout opened by a click stays loaded with nothing asked of it.
    /// Long enough to cover reaching for the same groups again during a session,
    /// short enough that the memory it holds goes back soon after.
    /// </summary>
    private static readonly TimeSpan ClickWarmLife = TimeSpan.FromMinutes(10);

    /// <summary>How long a flyout the watcher started stays loaded with nothing asked of it.</summary>
    private static readonly TimeSpan WatcherWarmLife = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Keeps a flyout opened by a click loaded once it closes, so it can take the
    /// next clicks itself. Not when the hover watcher is running, which keeps its
    /// own warm flyout and would fight a second one for the channel, nor when one
    /// came up while this one was loading.
    /// </summary>
    private void StayWarm(PopupWindow window)
    {
        if (HoverService.IsRunning() || FlyoutChannel.IsFlyoutReady()) return;

        window.KeepForReuse();
        Serve(window, ClickWarmLife, needsWatcher: false);
    }


    /// <summary>
    /// Passed with "--warm" when the user asked for groups to open at once (issue
    /// #11): the flyout then stays for as long as the watcher does, however long
    /// nothing is asked of it, instead of going after a few idle minutes.
    /// </summary>
    public const string KeepArgument = "--keep";

    /// <summary>
    /// The warm mode. One flyout is loaded and painted off screen, then shows and
    /// hides itself on request for as long as the watcher keeps it around.
    ///
    /// It has to be loaded with something, since a window with no content cannot be
    /// laid out, so it takes the first group it finds; whatever it is actually asked
    /// for replaces that in about fifty milliseconds.
    ///
    /// Kept for good (<paramref name="keep"/>), it hands its memory back as soon as
    /// it is painted, as a parked flyout does: it may wait for hours.
    /// </summary>
    private void RunWarm(bool keep)
    {
        // A flyout a click left loaded is already doing this job, and the watcher
        // talks to it just the same. A second one would only fight it for the channel.
        if (FlyoutChannel.IsFlyoutReady())
        {
            Shutdown();
            return;
        }

        // With no group made yet there is nothing to borrow, so it lays out an empty
        // one. Leaving instead had the watcher start a new flyout every half second
        // for as long as the cursor stayed on the taskbar (issue #6).
        Category seed = FirstGroup() ?? new Category { ShortcutList = new List<ProgramShortcut>() };

        var window = new PopupWindow(seed);
        window.Prewarm();
        Serve(window, keep ? Timeout.InfiniteTimeSpan : WatcherWarmLife, needsWatcher: true);
        if (keep) window.HideForReuse();
    }

    /// <summary>
    /// Makes <paramref name="window"/> the warm flyout: listening on the channel,
    /// and gone once nobody has asked anything of it for <paramref name="idle"/>.
    /// </summary>
    private void Serve(PopupWindow window, TimeSpan idle, bool needsWatcher)
    {
        var stop = new CancellationTokenSource();
        Exit += (_, _) => stop.Cancel();

        // A warm flyout holds a lot of memory and has no window anyone can see, so
        // it must never outlive the reason it was kept. One the watcher started
        // goes with the watcher: the watcher stops it on the way out, but a watcher
        // that is killed outright cannot, and an invisible orphan of 160 MB is the
        // worst thing this feature could leave behind. Any of them goes after a
        // spell with nothing asked of it.
        StartOrphanGuard(window, stop, idle, needsWatcher);

        var listener = new Thread(() => FlyoutChannel.Listen(
            message => Dispatcher.Invoke(() => Handle(window, message)), stop.Token))
        {
            IsBackground = true,
            Name = "flyout-channel"
        };
        listener.Start();

        // Only now, with the window painted and the pipe being served, do we say we
        // are ready. Saying it any earlier is what lost the first showing.
        _ready = FlyoutChannel.CreateReady();
        Exit += (_, _) => { try { _ready?.Dispose(); } catch { } };

        // Pre-warm UI Automation and button positions once idle so later clicks
        // stay fast without paying cold UIA setup on the click path.
        Dispatcher.BeginInvoke(TaskbarHelper.WarmButtonCacheAsync, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private EventWaitHandle? _ready;


    /// <summary>
    /// Ends the warm flyout if the watcher it depends on is gone, or if nothing has
    /// been asked of it for <paramref name="idle"/>. Either means nobody is coming
    /// back for it.
    /// </summary>
    private void StartOrphanGuard(PopupWindow window, CancellationTokenSource stop, TimeSpan idle, bool needsWatcher)
    {
        var lastAsk = DateTime.UtcNow;
        TouchMessage = () => lastAsk = DateTime.UtcNow;

        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        timer.Tick += (_, _) =>
        {
            bool watcherGone = needsWatcher && !HoverService.IsRunning();

            // A panel still on screen is in use, however long ago it was asked for.
            // One kept for good is never forgotten, only orphaned.
            bool forgotten = idle != Timeout.InfiniteTimeSpan
                && window.IsParked && DateTime.UtcNow - lastAsk > idle;
            if (!watcherGone && !forgotten && !_quitAsked) return;

            // Something a right-click menu command opened is still up, and it lives
            // in this process: wait for the user to be done with it.
            if (ShellContextMenu.HasWindowsBesides(new System.Windows.Interop.WindowInteropHelper(window).Handle))
                return;

            timer.Stop();
            stop.Cancel();
            Shutdown();
        };
        timer.Start();
    }

    private static Action? TouchMessage;

    /// <summary>The watcher asked this flyout to go while a menu command's window was still up.</summary>
    private bool _quitAsked;

    protected override void OnExit(ExitEventArgs e)
    {
        ShellContextMenu.ReleaseClipboard();
        base.OnExit(e);
    }

    /// <summary>Carries out one request from the watcher or from a click.</summary>
    private void Handle(PopupWindow window, string message)
    {
        TouchMessage?.Invoke();

        if (message == "quit")
        {
            // Left to the guard while a window from a right-click menu command is
            // up: ending now would close it under the user.
            if (ShellContextMenu.HasWindowsBesides(new System.Windows.Interop.WindowInteropHelper(window).Handle))
            {
                window.HideForReuse();
                _quitAsked = true;
                return;
            }
            Shutdown();
            return;
        }

        if (message == "hide")
        {
            window.HideForReuse();
            return;
        }

        if (message == "wake")
        {
            // Queued, not done here: the channel is busy until this returns, and a click
            // that finds it busy for too long gives this panel up.
            window.Dispatcher.BeginInvoke(window.Wake, System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        if (FlyoutChannel.TryParseClick(message, out string clicked, out var origin, out bool fromTray, out string? desktopIcon))
        {
            ShowGroup(window, clicked, null, origin, fromTray, desktopIcon);
            return;
        }

        if (!FlyoutChannel.TryParseShow(message, out string group,
                out int left, out int top, out int right, out int bottom))
            return;

        ShowGroup(window, group, new HoverAnchor(left, top, right, bottom));
    }

    internal static void ShowGroup(PopupWindow window, string group, HoverAnchor? anchor, System.Drawing.Point? origin = null, bool fromTray = false, string? desktopIcon = null)
    {
        // Clicked while it was already up by hover: there is nothing to show again.
        if (anchor is null && !fromTray && desktopIcon is null && window.HoldOpen(group)) return;
        if (anchor is not null && window.AlreadyShows(group, anchor)) return;

        string dir = Path.Combine(Paths.ConfigPath, group);
        if (!File.Exists(Path.Combine(dir, "ObjectData.xml"))) return;

        try
        {
            window.ShowFor(new Category(dir), anchor, origin, fromTray, desktopIcon);
        }
        catch
        {
            // A group that will not load must not take the warm flyout down with it;
            // the next group asked for may well be fine.
        }
    }

    /// <summary>
    /// Any readable group, used only to give the warm window something to lay out.
    /// Not one that shows a folder: listing it would cost the warm start a folder's
    /// worth of reading for nothing, as the first real showing replaces it anyway.
    /// </summary>
    private static Category? FirstGroup()
    {
        try
        {
            foreach (string dir in Directory.GetDirectories(Paths.ConfigPath))
            {
                if (!File.Exists(Path.Combine(dir, "ObjectData.xml"))) continue;
                try
                {
                    var group = new Category(dir);
                    if (!group.IsFolderGroup) return group;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    // Only one flyout should ever be on screen. Opening a second group used to
    // stack another panel on top of the first, and any flyout that had gone stale
    // stayed there for good. Killing the previous instances is safe: the process
    // owns nothing but the panel, and whatever it launched is already its own
    // process by then.
    private static void CloseOtherFlyouts()
    {
        int self = Environment.ProcessId;
        int warm = WarmProcessId();

        // By whatever name this one runs under: "Panel" where it is installed, next to
        // the launcher, which must be left alone to finish passing its click on.
        string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "TaskbarGroups.Panel";
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (p.Id == self) continue;

                // The warm flyout is not a stale panel, it is the one waiting to be
                // fast. Ask it to put its panel away and leave the process alone,
                // otherwise every click would throw away the head start.
                if (p.Id == warm) { FlyoutChannel.Hide(); continue; }

                // Ran a command from its right-click menu and may be holding the
                // window that command opened. It ends itself once that is closed.
                if (EventWaitHandle.TryOpenExisting(ShellContextMenu.BusyName(p.Id), out EventWaitHandle? busy))
                {
                    busy.Dispose();
                    continue;
                }

                try { p.Kill(); } catch { /* already gone, or not ours to kill */ }
            }
        }
    }

    /// <summary>
    /// The warm flyout's process id, or 0 if none is running. Found through its
    /// window title rather than by reading command lines, which needs WMI and is
    /// far too slow to sit in the path of showing a panel.
    /// </summary>
    private static int WarmProcessId()
    {
        try
        {
            IntPtr hwnd = FindWindow(null, PanelClick.WarmWindowTitle);
            if (hwnd == IntPtr.Zero) return 0;
            GetWindowThreadProcessId(hwnd, out int pid);
            return pid;
        }
        catch { return 0; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? title);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
}
