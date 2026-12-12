using System;
using System.Runtime.CompilerServices;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background;

/// <summary>
/// Entry point, ahead of WPF.
///
/// A click on a pinned group starts this process with the group's name, and from
/// cold that costs the best part of a second: .NET, then WPF, then a window laid
/// out and painted for the first time. When a flyout is already loaded and waiting
/// (the hover watcher keeps one, and a flyout opened by a click stays a while), all
/// of that has been paid for, so this process only passes the name on and leaves.
/// It does so before WPF is touched at all: loading it is most of the cost being
/// avoided. An installed copy has the launcher do it, in native code and without
/// loading .NET either; see <see cref="PanelClick"/>.
/// </summary>
internal static class Program
{
    /// <summary>The click this process has to show a panel for, or null if it was started by something else.</summary>
    internal static PanelClick? Click { get; private set; }

    [STAThread]
    private static void Main(string[] args)
    {
        if (Array.Exists(args, arg => string.Equals(arg, Category.SeparatorArgument, StringComparison.OrdinalIgnoreCase)))
            return;

        // From the launcher, which already did all of the below (issue #37).
        Click = PanelClick.Relayed(args);
        if (Click is null)
        {
            Click = PanelClick.Read(args);

            // The second click on a group's button closes its panel instead of opening
            // it again: pressing the button already closed it (issue #17).
            if (Click is not null && ClickToggle.JustClosed(Click.Group)) return;

            if (Click is not null && Click.HandOff())
            {
                OpenTimes.Note("warm", Click.StartMs, Click.Age);
                return;
            }
        }
        RunWpf();
    }

    // Kept out of Main so that JIT-compiling Main does not load WPF for the
    // hand-off, which never needs it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunWpf()
    {
        // App.xaml declares nothing, so WPF generates no InitializeComponent for it.
        new App().Run();
    }
}
