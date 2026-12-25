using System;
using System.IO;
using TaskbarGroups.Core;
using Xunit;

// Issue #37, the app's own menu: which programs can be run as administrator from it, and
// what "Open file location" shows.
public class ProgramPlaceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tbg place, ").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Make(string name)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, "");
        return path;
    }

    private string Link(string name, string target)
    {
        string link = Path.Combine(_root, name + ".lnk");
        ShellLink.InstallShortcut(target, "", name, _root, target, link, "");
        return link;
    }

    private static ProgramShortcut Entry(string path, bool admin = false) => new() { FilePath = path, name = "x", RunAsAdmin = admin };

    [Fact]
    public void AProgramOrAShortcutToOneCanBeElevated()
    {
        string exe = Make("a program.exe"), link = Link("Program", exe);
        Assert.Equal(exe, ProgramPlace.ToElevate(Entry(exe)));
        Assert.Equal(link, ProgramPlace.ToElevate(Entry(link)));      // the shortcut itself, for its arguments
        Assert.Null(ProgramPlace.ToElevate(Entry(exe, admin: true))); // "Open" does it already
    }

    [Fact]
    public void WhatIsNotAProgramCannot()
    {
        string text = Make("list.txt");
        Assert.Null(ProgramPlace.ToElevate(Entry(text)));
        Assert.Null(ProgramPlace.ToElevate(Entry(Link("List", text))));
        Assert.Null(ProgramPlace.ToElevate(Entry(_root)));
        Assert.Null(ProgramPlace.ToElevate(Entry("https://example.com/setup.exe")));
        Assert.Null(ProgramPlace.ToElevate(ProgramShortcut.ForGroup("Games")));
    }

    [Fact]
    public void ItsPlaceIsTheProgramsAndNotTheShortcuts()
    {
        string exe = Make("a program.exe"), link = Link("Program", exe);
        Assert.Equal(exe, ProgramPlace.ToShow(Entry(link)));
        Assert.Equal(_root, ProgramPlace.ToShow(Entry(_root)));

        File.Delete(exe);
        Assert.Equal(link, ProgramPlace.ToShow(Entry(link)));         // its program is gone: the shortcut is what there is
        Assert.Null(ProgramPlace.ToShow(Entry(exe)));
        Assert.Null(ProgramPlace.ToShow(Entry("https://example.com")));
    }
}
