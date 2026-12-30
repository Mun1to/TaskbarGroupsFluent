using System.Drawing;
using TaskbarGroups.Background.Helpers;
using Xunit;

// Where the panel of a group on the desktop opens, on a screen of 1920 by 1200 with the taskbar at the bottom.
public class IconPlaceTests
{
    private static readonly Rectangle Screen = Rectangle.FromLTRB(0, 0, 1920, 1140);
    private const int Gap = 5;

    private static (Point At, TaskbarHelper.Edge From) Place(int x, int y, int width = 400, int height = 300)
        => IconPlace.Beside(new Rectangle(x, y, 120, 156), new Size(width, height), Screen, Gap);

    [Fact] // Most icons are on the left: the panel has the whole screen to their right.
    public void ToTheRightOfTheIconAndLevelWithIt()
        => Assert.Equal((new Point(125, 470), TaskbarHelper.Edge.Left), Place(0, 470));

    [Fact]
    public void ToTheLeftWhereTheScreenRunsOut()
        => Assert.Equal((new Point(1800 - 5 - 400, 470), TaskbarHelper.Edge.Right), Place(1800, 470));

    [Fact] // Up until it fits, still beside it.
    public void NeverBehindTheTaskbar()
        => Assert.Equal((new Point(125, 1140 - 5 - 300), TaskbarHelper.Edge.Left), Place(0, 938));

    [Fact]
    public void ARowAsWideAsTheScreenGoesBelowOrAbove()
    {
        Assert.Equal((new Point(5, 470 + 156 + 5), TaskbarHelper.Edge.Top), Place(300, 470, width: 1900, height: 90));
        Assert.Equal((new Point(5, 938 - 5 - 90), TaskbarHelper.Edge.Bottom), Place(300, 938, width: 1900, height: 90));
    }

    [Fact] // Whatever else, the panel is whole on its screen and off its icon.
    public void NeverOverItsIconNorOffTheScreen()
    {
        for (int x = 0; x <= 1800; x += 120)
        for (int y = 2; y <= 938; y += 156)
        foreach (var (w, h) in new[] { (90, 1000), (400, 300), (900, 700), (1700, 90) })
        {
            var panel = new Rectangle(Place(x, y, w, h).At, new Size(w, h));
            Assert.True(Screen.Contains(panel), $"{x},{y} {w}x{h}: {panel}");
            Assert.False(panel.IntersectsWith(new Rectangle(x, y, 120, 156)), $"{x},{y} {w}x{h}: {panel}");
        }
    }

    [Fact] // As measured: icons of 48 at 125 %, in columns of 120. The picture is in the middle of it.
    public void AnIconTakesUpItsWholeColumn()
        => Assert.Equal(new Rectangle(0, 938, 120, 156), DesktopIcons.Cell(new Point(30, 938), new Size(120, 156), 60));
}
