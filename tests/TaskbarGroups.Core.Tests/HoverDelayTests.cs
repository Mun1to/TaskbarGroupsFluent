using System;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

// Issue #40: the shortest wait to open on hover was still slower than the taskbar's own.
public class HoverDelayTests
{
    /// <summary>How often the watcher looks, and how coarse the timers of Windows are.</summary>
    private const int Tick = 60;
    private const double Clock = 15.625;

    [Fact]
    public void TheWaitsGoFromShortToLong()
        => Assert.Equal(HoverDelay.Choices.Select(c => c.Ms).OrderBy(ms => ms), HoverDelay.Choices.Select(c => c.Ms));

    // What each of them was called before the shortest one came.
    [Theory]
    [InlineData(200, "Loc_Settings_DelayFast")]
    [InlineData(400, "Loc_Settings_DelayNormal")]
    [InlineData(700, "Loc_Settings_DelayRelaxed")]
    public void AChoiceMadeBeforeKeepsItsNameAndItsWait(int stored, string name)
        => Assert.Equal((stored, name), HoverDelay.Choices[HoverDelay.Closest(stored)]);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 0)]
    [InlineData(250, 1)]
    [InlineData(5000, 3)]
    public void AWaitTypedByHandShowsAsTheNearestOne(int stored, int choice)
        => Assert.Equal(choice, HoverDelay.Closest(stored));

    [Fact]
    public void EveryWaitHasItsText()
    {
        var english = LocalizationParityTests.Read("en");
        foreach (var (_, name) in HoverDelay.Choices) Assert.Contains(name, english.Keys);
    }

    /// <summary>
    /// The watcher as it runs, with the cursor arriving at any point between two looks.
    /// Looking only every tick, 200 ms took 250 from the first look that saw the cursor.
    /// </summary>
    [Fact]
    public void ThePanelOpensWhenTheWaitIsUpAndNotAtTheNextTick()
    {
        foreach (var (wait, _) in HoverDelay.Choices)
        {
            double waited = 0;
            int looks = 0;
            while (waited < wait)
            {
                int next = HoverDelay.NextLook(waited, wait, Tick);
                Assert.InRange(next, 1, Tick);
                waited += Math.Ceiling(next / Clock) * Clock;
                looks++;
            }
            Assert.InRange(waited, wait, wait + Clock);
            Assert.InRange(looks, 1, wait / Tick + 2);
        }
    }
}
