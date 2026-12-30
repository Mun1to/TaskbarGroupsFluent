using System;
using System.IO;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

internal static class RunningProgramsReading
{
    public static bool Has(this RunningPrograms open, ProgramShortcut entry) => open.Of(entry) != RunningState.Closed;
}

// Issue #37: which programs of a group are open. The windows are made up here, so what
// is tested is who gets the mark and who does not.
public class RunningProgramsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tbg-running-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private static RunningPrograms Open(params (string Path, string AppId)[] windows)
        => new(Array.ConvertAll(windows, w => new RunningPrograms.Window(w.Path, w.AppId)));

    private static ProgramShortcut Program(string path) => new() { FilePath = path, name = "x" };

    private string Link(string name, string target, string appId, string arguments = "")
    {
        File.WriteAllText(target, "");
        string link = Path.Combine(_root, name + ".lnk");
        ShellLink.InstallShortcut(target, appId, name, _root, target, link, arguments);
        return link;
    }

    [Fact]
    public void AProgramWithAWindowIsRunning_WhateverTheCase()
    {
        var open = Open((@"C:\Apps\Notes.exe", ""));
        Assert.True(open.Has(Program(@"c:\apps\notes.EXE")));
        Assert.False(open.Has(Program(@"C:\Other\Notes.exe")));
    }

    [Fact]
    public void AShortcutIsRunningWhenItsProgramIs()
    {
        string exe = Path.Combine(_root, "Notes.exe");
        string link = Link("Notes", exe, "");
        Assert.True(Open((exe, "")).Has(Program(link)));
        Assert.False(Open((@"C:\Apps\Other.exe", "")).Has(Program(link)));
    }

    [Fact] // Short mark or long one: minimized only when none of its windows is on the screen.
    public void AProgramIsMinimizedWhenAllItsWindowsAre()
    {
        RunningState Of(params bool[] minimized) => new RunningPrograms(
            minimized.Select(m => new RunningPrograms.Window(@"C:\Apps\Notes.exe", "", m))).Of(Program(@"C:\Apps\Notes.exe"));

        Assert.Equal(RunningState.Closed, Of());
        Assert.Equal(RunningState.Minimized, Of(true));
        Assert.Equal(RunningState.Minimized, Of(true, true));
        Assert.Equal(RunningState.Open, Of(false));
        Assert.Equal(RunningState.Open, Of(true, false));
        Assert.Equal(RunningState.Open, Of(false, true));
    }

    [Fact] // The previews show one card for each of these, so no more and no fewer.
    public void AProgramHasItsOwnWindowsAndInTheOrderTheyCame()
    {
        const string notes = @"C:\Apps\Notes.exe", browser = @"C:\Apps\chrome.exe";
        var open = new RunningPrograms(new RunningPrograms.Window[]
        {
            new(notes, "", false, 1), new(browser, "Chrome", false, 2), new(notes, "", true, 3),
            new(browser, "Chrome._crx_mail", false, 4), new(browser, "Chrome", true, 5)
        });

        Assert.Equal(new IntPtr[] { 1, 3 }, open.WindowsOf(Program(notes)));
        Assert.Equal(new IntPtr[] { 2, 5 }, open.WindowsOf(Program(browser)));
        Assert.Equal(new IntPtr[] { 4 }, open.WindowsOf(Program(Link("Mail", Path.Combine(_root, "chrome.exe"), "Chrome._crx_mail", "--app-id=mail"))));
        Assert.Empty(open.WindowsOf(Program(@"C:\Apps\Other.exe")));
        Assert.Empty(open.WindowsOf(ProgramShortcut.ForGroup("Games")));
    }

    [Fact] // "Open all" brings this one to the front instead of starting the program again.
    public void AnOpenProgramHasAWindowToGoTo_TheOneUsedLast()
    {
        const string notes = @"C:\Apps\Notes.exe";
        var open = new RunningPrograms(new RunningPrograms.Window[] { new(@"C:\Apps\Other.exe", "", false, 1), new(notes, "", false, 2), new(notes, "", true, 3) });
        Assert.Equal(2, open.WindowInsteadOf(Program(notes)));
        Assert.Equal(0, open.WindowInsteadOf(Program(@"C:\Apps\Gone.exe")));
        Assert.Equal(0, open.WindowInsteadOf(ProgramShortcut.ForGroup("Games")));
        Assert.Equal(0, open.WindowInsteadOf(ProgramShortcut.ForSeparator("Work")));
    }

    [Fact] // The browser being open does not mean that page is: it has to be opened.
    public void WhatAsksItsProgramForSomethingOfItsOwnIsAlwaysStarted()
    {
        string browser = Path.Combine(_root, "chrome.exe");
        var open = new RunningPrograms(new RunningPrograms.Window[] { new(browser, "Chrome", false, 1), new(browser, "Chrome._crx_mail", false, 2) });

        Assert.Equal(1, open.WindowInsteadOf(Program(Link("Chrome", browser, "Chrome"))));
        Assert.Equal(0, open.WindowInsteadOf(Program(Link("Page", browser, "Chrome", "https://example.com"))));
        Assert.Equal(0, open.WindowInsteadOf(Program(Link("Own page", browser, "", "https://example.com"))));
        Assert.Equal(0, open.WindowInsteadOf(new ProgramShortcut { FilePath = browser, name = "x", Arguments = "https://example.com" }));
        Assert.Equal(0, open.WindowInsteadOf(new ProgramShortcut { FilePath = browser, name = "x", StartIn = @"D:\Work" }));
        // A web app has a window of its own, whatever its shortcut passes to the browser.
        Assert.Equal(2, open.WindowInsteadOf(Program(Link("Mail", browser, "Chrome._crx_mail", "--app-id=mail"))));
        // The mark is another matter: its program is open.
        Assert.Equal(RunningState.Open, open.Of(Program(Link("Page", browser, "Chrome", "https://example.com"))));
    }

    [Fact] // Both are chrome.exe: the id is what tells the web app from the browser.
    public void AWebAppIsNotTakenForItsBrowser()
    {
        string browser = Path.Combine(_root, "chrome.exe");
        string mail = Link("Mail", browser, "Chrome._crx_mail", "--app-id=mail");
        string chrome = Link("Chrome", browser, "Chrome");

        var onlyBrowser = Open((browser, "Chrome"));
        Assert.True(onlyBrowser.Has(Program(chrome)));
        Assert.False(onlyBrowser.Has(Program(mail)));

        var onlyMail = Open((browser, "Chrome._crx_mail"));
        Assert.False(onlyMail.Has(Program(chrome)));
        Assert.True(onlyMail.Has(Program(mail)));

        // Added by its .exe, the browser has no id of its own to tell.
        Assert.True(onlyBrowser.Has(Program(browser)));
        Assert.False(onlyMail.Has(Program(browser)));
    }

    [Fact] // In a group that shows "All apps" an app is an item of that folder.
    public void AnAppOfTheApplicationsFolderGoesByItsIdToo()
    {
        foreach (var real in ShellFolder.List(ShellFolder.AllApps, out _).Take(20))
        {
            string id = ShellFolder.AppIdOf(real.Id);
            Assert.False(string.IsNullOrEmpty(id), real.Name);
            var app = new ProgramShortcut { ShellItem = real.Id, name = real.Name };
            Assert.True(Open((@"C:\Windows\System32\ApplicationFrameHost.exe", id)).Has(app), real.Name);
            Assert.False(Open((@"C:\Windows\System32\ApplicationFrameHost.exe", "Other.App_abc!App")).Has(app), real.Name);
        }
        Assert.Null(ShellFolder.AppIdOf(Path.Combine(Environment.SystemDirectory, "notepad.exe")));
        Assert.Null(ShellFolder.AppIdOf(null));
    }

    [Fact]
    public void AStoreAppGoesByItsId()
    {
        var app = new ProgramShortcut { FilePath = "Some.App_abc!App", isWindowsApp = true, name = "x" };
        Assert.True(Open((@"C:\Windows\System32\ApplicationFrameHost.exe", "Some.App_abc!App")).Has(app));
        Assert.False(Open((@"C:\Windows\System32\ApplicationFrameHost.exe", "Other.App_abc!App")).Has(app));
    }

    [Fact] // Its entry names no program, and its windows may or may not carry the id.
    public void FileExplorerIsKnownEitherWay()
    {
        var explorer = new ProgramShortcut { FilePath = "Microsoft.Windows.Explorer", isWindowsApp = true, name = "x" };
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.True(Open((exe, "")).Has(explorer));
        Assert.True(Open((exe, "Microsoft.Windows.Explorer")).Has(explorer));
        Assert.False(Open((@"C:\Apps\Notes.exe", "")).Has(explorer));
    }

    [Fact]
    public void WhatIsNotAProgramIsNeverMarked()
    {
        var open = Open((@"C:\Windows\explorer.exe", ""), (@"C:\Apps\Notes.exe", ""));
        Assert.False(open.Has(ProgramShortcut.ForGroup("Games")));
        Assert.False(open.Has(Program(@"C:\Docs\list.txt")));
        Assert.False(open.Has(Program(@"C:\Docs")));
        Assert.False(open.Has(Program("https://example.com/notes.exe")));
        Assert.False(open.Has(Program(Path.Combine(_root, "gone.lnk"))));
    }

    [Fact]
    public void LookingAtTheRealWindowsDoesNotFail() => Assert.NotNull(RunningPrograms.Now());
}
