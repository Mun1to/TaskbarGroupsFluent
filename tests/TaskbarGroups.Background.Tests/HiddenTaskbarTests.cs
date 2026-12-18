using System.Drawing;
using TaskbarGroups.Background.Helpers;
using Xunit;

// Issue #37: with a taskbar that hides itself, a panel opened while it was out of
// sight or sliding went to the edge of the screen, and the taskbar came back over it.
public class HiddenTaskbarTests
{
    private static readonly Rectangle Screen = new(0, 0, 1920, 1080);
    private static readonly Rectangle Bottom = new(0, 1032, 1920, 48);

    [Theory]
    [InlineData(0, 1032, 1920, 48)]   // showing
    [InlineData(0, 1050, 1920, 48)]   // sliding
    [InlineData(0, 1078, 1920, 48)]   // hidden, with the two pixels that bring it back
    [InlineData(0, 1080, 1920, 48)]   // hidden, with none
    public void ATaskbarThatHidesIsTakenWhereItShows(int x, int y, int w, int h)
    {
        var now = new Rectangle(x, y, w, h);
        Assert.True(TaskbarHelper.Peeks(now, Screen));
        Assert.Equal(Bottom, TaskbarHelper.Shown(now, Screen));
    }

    [Fact]
    public void OnTheOtherEdgesToo()
    {
        Assert.Equal(new Rectangle(0, 0, 1920, 48), TaskbarHelper.Shown(new Rectangle(0, -46, 1920, 48), Screen));
        Assert.Equal(new Rectangle(0, 0, 62, 1080), TaskbarHelper.Shown(new Rectangle(-60, 0, 62, 1080), Screen));
        Assert.Equal(new Rectangle(1858, 0, 62, 1080), TaskbarHelper.Shown(new Rectangle(1918, 0, 62, 1080), Screen));
    }

    [Theory]
    [InlineData(1920, 1032, 1920, 48)]     // the screen to the right has its own
    [InlineData(1919, 1032, 1920, 48)]     // and scaling can round it a pixel onto this one
    [InlineData(-32000, -32000, 1920, 48)] // parked, from a screen that was unplugged
    [InlineData(0, 1200, 1920, 48)]
    public void AnotherTaskbarIsNotThisScreens(int x, int y, int w, int h)
        => Assert.False(TaskbarHelper.Peeks(new Rectangle(x, y, w, h), Screen));

    [Fact]
    public void AButtonComesBackWithItsTaskbar()
    {
        // Read with the taskbar hidden, 46 px below.
        Assert.Equal(new Rectangle(850, 1032, 44, 48), TaskbarHelper.InPlace(new Rectangle(850, 1078, 44, 48), Bottom, 0, -46));
        // The taskbar was hidden, and had come back by the time the button was read.
        Assert.Equal(new Rectangle(850, 1032, 44, 48), TaskbarHelper.InPlace(new Rectangle(850, 1032, 44, 48), Bottom, 0, -46));
        // Caught in between: its place along the taskbar is what the panel goes by.
        Assert.Equal(new Rectangle(850, 1032, 44, 48), TaskbarHelper.InPlace(new Rectangle(850, 1078, 44, 48), Bottom, 0, -10));
        // A taskbar that stays put changes nothing.
        Assert.Equal(new Rectangle(850, 1500, 44, 48), TaskbarHelper.InPlace(new Rectangle(850, 1500, 44, 48), Bottom, 0, 0));
    }
}
