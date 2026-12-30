using System.Drawing;
using TaskbarGroups.Core;
using Xunit;

public class FlyoutClickTests
{
    [Fact]
    public void WarmClickKeepsItsLaunchPointOnAMonitorLeftOfPrimary()
    {
        Assert.True(FlyoutChannel.TryParseClick("click\tWork apps\t-1300\t996", out var group, out var point));
        Assert.Equal("Work apps", group);
        Assert.Equal(new Point(-1300, 996), point);
    }

    [Fact]
    public void EarlierClientsCanStillSendJustTheGroup()
    {
        Assert.True(FlyoutChannel.TryParseClick("click\tWork apps", out var group, out var point));
        Assert.Equal("Work apps", group);
        Assert.Null(point);
    }

    // Issue #36: a group by the clock that is also pinned on the taskbar opened over
    // its pinned button. The click by the clock now says where it came from, and the
    // flyout must still take it.
    [Fact]
    public void ClickByTheClockStillOpensItsPanel()
    {
        Assert.True(FlyoutChannel.TryParseClick("click	Work apps	1850	1060	tray", out var group, out var point));
        Assert.Equal("Work apps", group);
        Assert.Equal(new Point(1850, 1060), point);
    }

    [Fact]
    public void ClickByTheClockSaysSoAllTheWayToTheFlyout()
    {
        string message = FlyoutChannel.ClickMessage("Work apps", new Point(1850, 1060), fromTray: true);
        Assert.True(FlyoutChannel.TryParseClick(message, out var group, out var point, out bool fromTray));
        Assert.Equal("Work apps", group);
        Assert.Equal(new Point(1850, 1060), point);
        Assert.True(fromTray);
    }

    [Fact]
    public void AClickOnTheDesktopSaysOnWhichIcon()
    {
        string message = FlyoutChannel.ClickMessage("Work apps", new Point(80, 300), fromTray: false, @"C:\Users\me\Desktop\Work apps.lnk");
        Assert.True(FlyoutChannel.TryParseClick(message, out var group, out var point, out bool fromTray, out string icon));
        Assert.Equal(("Work apps", new Point(80, 300), false, @"C:\Users\me\Desktop\Work apps.lnk"), (group, point.Value, fromTray, icon));

        Assert.True(FlyoutChannel.TryParseClick("click\tWork apps\t80\t300", out _, out _, out _, out icon));
        Assert.Null(icon);
        Assert.False(FlyoutChannel.TryParseClick("click\tWork apps\t80\t300\tdesktop\t", out _, out _));
        Assert.False(FlyoutChannel.TryParseClick("click\tWork apps\t80\t300\tdesktop", out _, out _));
        Assert.False(FlyoutChannel.TryParseClick("click\tWork apps\t80\t300\ttray\tC:\\x.lnk", out _, out _));
    }

    [Fact]
    public void ClickOnThePinnedButtonStillFollowsIt()
    {
        string message = FlyoutChannel.ClickMessage("Work apps", new Point(-1300, 996), fromTray: false);
        Assert.Equal("click\tWork apps\t-1300\t996", message);
        Assert.True(FlyoutChannel.TryParseClick(message, out _, out _, out bool fromTray));
        Assert.False(fromTray);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    public void OnlyTheIconByTheClockMarksItsStart(string value, bool tray)
        => Assert.Equal(tray, ClickSource.IsTray(value));

    // Issue #36, second round: moving the mouse sharply as the icon by the clock was
    // clicked opened the panel where the pointer had got to by the time the panel's
    // process started. The icon now passes where it is, and that is what counts.
    [Theory]
    [InlineData("1850,1060")]
    [InlineData("-1300,996")]
    public void TheIconByTheClockSaysWhereItIs(string value)
        => Assert.True(ClickSource.IsTray(value));

    [Fact]
    public void WhereTheIconIsGetsToThePanel()
    {
        string value = ClickSource.TrayValueAt(new Point(-1300, 996));
        Assert.True(ClickSource.TryReadTray(value, out var at));
        Assert.Equal(new Point(-1300, 996), at);

        Assert.True(ClickSource.TryReadTray(ClickSource.TrayValueAt(null), out var unknown));
        Assert.Null(unknown);
    }

    [Theory]
    [InlineData("1850")]
    [InlineData("1850,")]
    [InlineData("a,b")]
    [InlineData("1,2,3")]
    public void AMangledPlaceIsNotTheIcon(string value)
        => Assert.False(ClickSource.TryReadTray(value, out _));

    [Theory]
    [InlineData("click\tWork\t125")]
    [InlineData("click\tWork\t125\tbad")]
    [InlineData("click\tWork\t125\t996\tother")]
    [InlineData("click\t\t125\t996")]
    [InlineData("show\tWork\t125\t996")]
    public void InvalidClickDoesNotOpenAPanel(string message)
        => Assert.False(FlyoutChannel.TryParseClick(message, out _, out _));
}
