using System;
using System.Diagnostics;
using System.Drawing;
using TaskbarGroups.Core;
using Xunit;

// Issue #37: a pinned group starts a small launcher, which passes the click on to the
// panel already loaded or, when there is none, to the program that will show it.
public class PanelClickTests
{
    private const string Started = "639000000000000000";

    [Theory]
    [InlineData(new[] { "Games" }, true)]
    [InlineData(new[] { "My", "Games" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--warm", "--keep" }, false)]
    [InlineData(new[] { "Games", "--open-all" }, false)]
    [InlineData(new[] { "--hover=1,2,3,4", "--dwell=200", "Games" }, false)]
    public void OnlyTheGroupsNameIsAClick(string[] args, bool click)
        => Assert.Equal(click, PanelClick.IsPlain(args));

    [Fact] // The panel is told what the launcher read, and nothing has to be read again.
    public void AClickReachesThePanelAsTheLauncherReadIt()
    {
        var click = PanelClick.FromRelay(new[] { "My", "Games" }, Started + "|123.5|-1920,1040|tray|panel-slow");

        var got = PanelClick.FromRelay(new[] { "My", "Games" }, click.ToRelay());

        Assert.Equal("My Games", got.Group);
        Assert.Equal(new Point(-1920, 1040), got.Origin);
        Assert.True(got.FromTray);
        Assert.Equal(123.5, got.StartMs);
        Assert.Equal("panel-slow", got.Why);
        Assert.Equal(new DateTime(639000000000000000, DateTimeKind.Utc), got.Started);
    }

    [Fact]
    public void TheIconOnTheDesktopIsPassedOnToo()
    {
        var click = PanelClick.FromRelay(new[] { "Games" }, Started + @"|12|80,300|desktop:C:\Users\me\Desktop\Games.lnk|no-panel");
        var got = PanelClick.FromRelay(new[] { "Games" }, click.ToRelay());
        Assert.Equal((@"C:\Users\me\Desktop\Games.lnk", false, new Point(80, 300)), (got.DesktopIcon, got.FromTray, got.Origin.Value));
    }

    [Fact]
    public void AClickWithNoKnownPlace_StaysWithout()
    {
        var got = PanelClick.FromRelay(new[] { "Games" }, Started + "|12|||no-panel");
        Assert.Null(got.Origin);
        Assert.False(got.FromTray);
        Assert.Null(got.DesktopIcon);
    }

    [Theory] // Then the panel's program takes the click as if it had been started by it.
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("x|12|1,2||no-panel")]
    [InlineData("99999999999999999999|12|1,2||no-panel")]
    [InlineData("9000000000000000000|12|1,2||no-panel")]
    [InlineData(Started + "|x|1,2||no-panel")]
    public void ARelayThatCannotBeRead_IsNoRelay(string relay)
        => Assert.Null(PanelClick.FromRelay(new[] { "Games" }, relay));

    [Fact] // The times users paste in the issues are counted from here.
    public void TheProcessStartIsTheOneWindowsKnows()
    {
        DateTime known = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        Assert.InRange((OpenTimes.ProcessStart() - known).TotalMilliseconds, -1, 1);
    }

    [Theory] // Whatever the pin passes goes on untouched: names come unquoted, with spaces.
    [InlineData(@"""C:\a b\x.exe"" My Games", " My Games")]
    [InlineData(@"C:\a\x.exe My  Games", " My  Games")]
    [InlineData(@"""C:\a b\x.exe""  --edit ""My Games""", @" --edit ""My Games""")]
    [InlineData(@"""C:\a b\x.exe"" ""ends in \\""", @" ""ends in \\""")]
    [InlineData(@"""C:\a b\x.exe""", "")]
    [InlineData(@"x.exe", "")]
    [InlineData("x.exe\tGames", " Games")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void TheArgumentsGoOnAsTheyCame(string line, string expected)
        => Assert.Equal(expected, CommandLine.Arguments(line));

    [Fact]
    public void ThePanelIsStartedWithTheSameArguments()
        => Assert.Equal(@"""C:\a b\Panel.exe"" My Games", CommandLine.For(@"C:\a b\Panel.exe", @"""C:\a b\x.exe"" My Games"));
}
