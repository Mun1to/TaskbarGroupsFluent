using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using TaskbarGroups.Core;
using Xunit;

// Issue #38: a program that closed as soon as it opened left nothing to tell it apart
// from one Windows turned down.
public class LaunchTraceTests
{
    private static (LaunchTrace trace, List<string> lines) Make()
    {
        var lines = new List<string>();
        return (new LaunchTrace(line => { lock (lines) lines.Add(line); }), lines);
    }

    [Fact]
    public void AProgramThatClosesAtOnceLeavesItsCode()
    {
        var (trace, lines) = Make();
        trace.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c exit 3") { CreateNoWindow = true });

        bool closed = SpinWait.SpinUntil(() => { lock (lines) return lines.Count == 2; }, TimeSpan.FromSeconds(9));
        Assert.True(closed, "Nothing was noted when it closed.");
        Assert.Contains("cmd.exe: started in ", lines[0]);
        Assert.Contains("closed by itself after ", lines[1]);
        Assert.EndsWith(" s, code 3", lines[1]);
    }

    [Fact]
    public void OneThatDoesNotStartSaysWhy_AndTheCallerStillHears()
    {
        var (trace, lines) = Make();
        Assert.ThrowsAny<Exception>(() => trace.Start(ProgramStart.For(@"C:\not here\at-all.exe", new ProgramShortcut())));
        Assert.Contains(@"C:\not here\at-all.exe: not started, ", Assert.Single(lines));
    }

    [Fact] // The file is meant to be pasted in an issue.
    public void TheUsersFolderAndTheArgumentsAreKeptOut()
    {
        var (trace, lines) = Make();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var entry = new ProgramShortcut { Arguments = "--token secret" };
        Assert.ThrowsAny<Exception>(() => trace.Start(ProgramStart.For(Path.Combine(home, "not-here.exe"), entry)));
        trace.Opened(Path.Combine(home, "Tools"));

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Contains("%USERPROFILE%", l));
        Assert.DoesNotContain(lines, l => l.Contains(home, StringComparison.OrdinalIgnoreCase) || l.Contains("secret"));
    }
}
