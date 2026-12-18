using TaskbarGroups.Core;
using Xunit;

// Issue #38: a program started from a group got the panel's folder as its working
// folder, and one that looks for its own files from there closed without a word.
public class ProgramStartTests
{
    [Theory]
    [InlineData(@"C:\MSFS SDK\Tools\CoherentGT Debugger\Debugger.exe", @"C:\MSFS SDK\Tools\CoherentGT Debugger")]
    [InlineData(@"C:\Users\someone\Desktop\Debugger.lnk", @"C:\Users\someone\Desktop")]
    [InlineData(@"\\server\tools\app\app.exe", @"\\server\tools\app")]
    [InlineData(@"D:\start.bat", @"D:\")]
    public void AProgramStartsInItsOwnFolder(string path, string folder)
        => Assert.Equal(folder, ProgramStart.For(path, new ProgramShortcut { FilePath = path }).WorkingDirectory);

    [Theory] // None of these has a folder to start in, and a made-up one stops Windows from opening it.
    [InlineData("steam://rungameid/10")]
    [InlineData("https://example.com/a/b")]
    [InlineData("shell:AppsFolder\\Some.App_123!App")]
    [InlineData("notepad.exe")]
    [InlineData(@"D:\")]
    [InlineData("")]
    [InlineData(null)]
    public void WhatIsNotAFileIsGivenNoFolder(string path)
        => Assert.Equal("", ProgramStart.FolderOf(path));

    [Fact]
    public void ArgumentsAndAnElevatedStartAreKept()
    {
        var start = ProgramStart.For(@"C:\a\b.exe", new ProgramShortcut { Arguments = "--x 1", RunAsAdmin = true });
        Assert.Equal("--x 1", start.Arguments);
        Assert.Equal("runas", start.Verb);
        Assert.True(start.UseShellExecute);
    }
}
