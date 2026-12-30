using TaskbarGroups.Background.Helpers;
using TaskbarGroups.Core;
using Xunit;

// "Open all" used to start everything again, open or not, and a big group at once.
public class OpenAllTests
{
    private static ProgramShortcut App(string name) => new() { FilePath = $@"C:\Apps\{name}.exe", name = name };

    private static RunningPrograms Running(params string[] names)
        => new(names.Select((n, i) => new RunningPrograms.Window($@"C:\Apps\{n}.exe", "", false, i + 1)));

    // What it does, in order: "+" for what it starts and "^" for what it brings to the front.
    private static string Run(OpenAll all, Func<IntPtr, bool> comes = null)
    {
        var done = new List<string>();
        all.Run(entry => done.Add("+" + entry.name), (entry, window) =>
        {
            done.Add("^" + entry.name + window);
            return comes?.Invoke(window) ?? true;
        });
        return string.Join(" ", done);
    }

    [Fact] // The first of the group is left on top, and what is starting comes up over it.
    public void WhatIsOpenComesToTheFrontAndOnlyTheRestIsStarted()
        => Assert.Equal("^Chat2 ^Mail1 +Notes +Music", Run(new OpenAll(new[] { App("Mail"), App("Notes"), App("Chat"), App("Music") }, Running("Mail", "Chat"))));

    [Fact]
    public void WithNothingOpenAllOfItIsStartedInItsOrder()
        => Assert.Equal("+Mail +Notes", Run(new OpenAll(new[] { App("Mail"), ProgramShortcut.ForSeparator("Work"), App("Notes") }, Running())));

    [Fact] // Closed in the meantime, or a window Windows keeps us away from.
    public void AWindowThatDoesNotComeHasItsProgramStarted()
        => Assert.Equal("^Chat2 ^Mail1 +Mail +Notes", Run(new OpenAll(new[] { App("Mail"), App("Chat"), App("Notes") }, Running("Mail", "Chat")), window => window != 1));

    [Fact] // Its panel ends this one, and with it whatever was left to start.
    public void AGroupInsideTheGroupGoesLast()
        => Assert.Equal("+Mail +Notes +Games", Run(new OpenAll(new[] { ProgramShortcut.ForGroup("Games"), App("Mail"), App("Notes") }, Running())));

    [Theory]
    [InlineData(8, 0, false)]
    [InlineData(9, 0, true)]
    [InlineData(12, 4, false)]  // four of them are open already
    [InlineData(12, 3, true)]
    public void ItAsksOnlyBeforeStartingMoreThanEight(int apps, int open, bool asks)
    {
        var names = Enumerable.Range(1, apps).Select(i => "App" + i).ToArray();
        var all = new OpenAll(names.Select(App).Append(ProgramShortcut.ForSeparator()), Running(names.Take(open).ToArray()));
        Assert.Equal(asks, all.Asks);
        Assert.Equal(apps - open, all.ToStart);
        Assert.Equal(open == 0 ? ItemMenu.OpenSoMany(apps) : ItemMenu.OpenTheOthers(apps - open), all.Question);
    }

    [Fact]
    public void AnEmptyGroupHasNothingToOpen() => Assert.Equal("", Run(new OpenAll(null, Running("Mail"))));
}
