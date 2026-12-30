using TaskbarGroups.Background.Helpers;
using Xunit;
using Box = TaskbarGroups.Background.Helpers.PreviewPlace.Box;

// Where the preview of an app's windows goes. A screen of 1920 by 1080, with a taskbar
// of 48 on one of its sides, and the preview always 8 from the panel.
public class PreviewPlaceTests
{
    private static readonly Box OverBar = new(0, 0, 1920, 1032);

    private static Box Place(Box panel, Box app, int w, int h, TaskbarHelper.Edge edge = TaskbarHelper.Edge.Bottom,
        Box? screen = null, params Box[] others)
    {
        var (x, y) = PreviewPlace.Of(panel, app, w, h, others, screen ?? OverBar, edge, 8);
        return new Box(x, y, x + w, y + h);
    }

    [Fact]
    public void ALowPanelHasItOverTheApp()
        => Assert.Equal(new Box(740, 620, 1180, 800), Place(new(800, 808, 1120, 1024), new(920, 850, 1000, 938), 440, 180));

    [Fact]
    public void ATallPanelHasItBesideLevelWithTheApp()
        => Assert.Equal(new Box(1008, 600, 1238, 770), Place(new(800, 400, 1000, 1024), new(810, 600, 990, 644), 230, 170));

    [Fact] // Its foot lines up with the panel's, clear of the taskbar.
    public void ItGoesNoLowerThanThePanel()
        => Assert.Equal(1024, Place(new(800, 400, 1000, 1024), new(810, 980, 990, 1020), 230, 170).Bottom);

    [Fact]
    public void WhereTheScreenEndsItGoesToTheOtherSide()
        => Assert.Equal(1482, Place(new(1720, 400, 1912, 1024), new(1730, 600, 1900, 644), 230, 170).Left);

    [Fact]
    public void ItStaysOnTheScreenNearItsEnds()
    {
        Assert.Equal(8, Place(new(4, 808, 324, 1024), new(20, 850, 100, 938), 440, 180).Left);
        Assert.Equal(1912, Place(new(1596, 808, 1916, 1024), new(1820, 850, 1900, 938), 440, 180).Right);
    }

    [Fact] // A subgroup sits to the right of the panel it came from: its preview goes past it, not over it.
    public void ItDoesNotCoverAnotherPanel()
    {
        Box parent = new(1100, 400, 1300, 1024), sub = new(1304, 700, 1688, 1024);
        Box beside = Place(new(1704, 400, 1904, 1024), new(1710, 600, 1900, 644), 230, 170, others: new Box(1400, 400, 1700, 1024));
        Assert.False(beside.Meets(new Box(1400, 400, 1700, 1024)));
        Assert.False(Place(sub, new(1320, 750, 1400, 838), 440, 180, others: parent).Meets(sub));
    }

    [Theory]
    [InlineData(TaskbarHelper.Edge.Top)]
    [InlineData(TaskbarHelper.Edge.Left)]
    [InlineData(TaskbarHelper.Edge.Right)]
    public void OnTheOtherSidesItGoesAwayFromTheTaskbar(TaskbarHelper.Edge edge)
    {
        Box panel = edge switch
        {
            TaskbarHelper.Edge.Top => new(800, 56, 1120, 272),
            TaskbarHelper.Edge.Left => new(56, 400, 376, 616),
            _ => new(1544, 400, 1864, 616),
        };
        Box screen = edge switch
        {
            TaskbarHelper.Edge.Top => new(0, 48, 1920, 1080),
            TaskbarHelper.Edge.Left => new(48, 0, 1920, 1080),
            _ => new(0, 0, 1872, 1080),
        };
        Box app = new(panel.Left + 100, panel.Top + 40, panel.Left + 180, panel.Top + 128);
        Box at = Place(panel, app, 230, 170, edge, screen);
        Assert.False(at.Meets(panel));
        Assert.Equal(8, edge switch
        {
            TaskbarHelper.Edge.Top => at.Top - panel.Bottom,
            TaskbarHelper.Edge.Left => at.Left - panel.Right,
            _ => panel.Left - at.Right,
        });
    }

    [Fact] // Nowhere to go without covering something: at least all of it can be seen.
    public void ItIsNeverOffTheScreen()
    {
        Box at = Place(new(10, 10, 630, 470), new(20, 60, 100, 148), 600, 300, screen: new(0, 0, 640, 480));
        Assert.True(at is { Left: >= 0, Top: >= 0, Right: <= 640, Bottom: <= 480 }, at.ToString());
    }
}
