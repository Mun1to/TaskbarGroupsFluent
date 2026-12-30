using System.Collections.Concurrent;
using TaskbarGroups.Core;
using TaskbarGroups.Hover;
using Xunit;

// Issue #37: the panel kept loaded is told that the cursor is coming, once per visit to
// the taskbar and not on each of the ten looks a second.
public sealed class WarmFlyoutTests : IDisposable
{
    private readonly string _before = Environment.GetEnvironmentVariable("TBGF_CHANNEL");

    public WarmFlyoutTests() => Environment.SetEnvironmentVariable("TBGF_CHANNEL", ".waketests");

    public void Dispose() => Environment.SetEnvironmentVariable("TBGF_CHANNEL", _before);

    [Fact]
    public void TheLoadedPanelIsWokenOncePerVisitToTheTaskbar()
    {
        var heard = new BlockingCollection<string>();
        using var stop = new CancellationTokenSource();
        var listener = new Thread(() => FlyoutChannel.Listen(heard.Add, stop.Token)) { IsBackground = true };
        listener.Start();

        using var warm = new WarmFlyout();
        warm.Wake();                                        // nobody is listening yet
        Assert.False(heard.TryTake(out _, 300));

        using var ready = FlyoutChannel.CreateReady();
        for (int look = 0; look < 5; look++) warm.Wake();
        Assert.True(heard.TryTake(out string message, 5000));
        Assert.Equal("wake", message);
        Assert.False(heard.TryTake(out _, 300));

        warm.LetSleep();
        warm.Wake();
        Assert.True(heard.TryTake(out message, 5000));
        Assert.Equal("wake", message);
        stop.Cancel();
    }
}
