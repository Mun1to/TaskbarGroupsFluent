using System;
using System.IO;
using TaskbarGroups.Core;
using Xunit;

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
