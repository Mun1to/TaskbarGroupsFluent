using System;
using System.IO;
using TaskbarGroups.Core;
using Xunit;

// In a home of their own, and not in the folder of temporary files, whose files are not followed.
[Collection("Paths")]
public sealed class FileTrailTests : IDisposable
{
    private readonly string _home = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "trail-" + Guid.NewGuid().ToString("N"))).FullName;

    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;

    public FileTrailTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(At("config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(At("Shortcuts")).FullName;
    }

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        Directory.Delete(_home, true);
    }

    private string At(params string[] path) => Path.Combine(_home, Path.Combine(path));

    private string Write(params string[] path)
    {
        string file = At(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, "x");
        return file;
    }

    [Fact]
    public void AFileIsFoundOnceRenamedAndMoved()
    {
        string old = Write("Report v1.docx"), trail = FileTrail.Of(old), now = At("Done", "Report v2.docx");
        Assert.Equal(49, trail.Length);
        Directory.CreateDirectory(At("Done"));
        File.Move(old, now);
        Assert.Equal(now, FileTrail.Where(trail, old));
        Assert.Equal(trail, FileTrail.Of(now));
    }

    [Fact]
    public void AFolderAndWhatIsInItAreFoundToo()
    {
        string file = Write("Old", "app.exe"), trail = FileTrail.Of(file), folder = FileTrail.Of(At("Old"));
        Directory.Move(At("Old"), At("New"));
        Assert.Equal(At("New"), FileTrail.Where(folder, At("Old")));
        Assert.Equal(At("New", "app.exe"), FileTrail.Where(trail, file));
    }

    [Fact]
    public void WhatIsGoneIsNotFoundInAnotherFileOfTheSameName()
    {
        string old = Write("app.exe"), trail = FileTrail.Of(old);
        File.Delete(old);
        Write("app.exe");
        Assert.Null(FileTrail.Where(trail, old));
    }

    [Theory] // An update sets the old program aside before it puts the new one there.
    [InlineData("app.exe.old")]
    [InlineData(@"Temp\app.exe")]
    [InlineData(@"$Recycle.Bin\app.exe")]
    public void WhatWasSetAsideIsNotFollowed(string aside)
    {
        string old = Write("app.exe"), trail = FileTrail.Of(old);
        Directory.CreateDirectory(Path.GetDirectoryName(At(aside)));
        File.Move(old, At(aside));
        Assert.Null(FileTrail.Where(trail, old));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789ABCDEF:0123")]
    [InlineData("zzzzzzzzzzzzzzzz:zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("0123456789ABCDEF:0123456789ABCDEF0123456789ABCDEF")]
    public void ATrailOfSomewhereElseLeadsNowhere(string trail) => Assert.Null(FileTrail.Where(trail, At("app.exe")));

    [Fact]
    public void NothingToRememberWhereThereIsNoFile()
    {
        Assert.Null(FileTrail.Of(At("not there.exe")));
        Assert.Null(FileTrail.Of(@"\\server\share\app.exe"));
        foreach (var ps in new[] { ProgramShortcut.ForGroup("G"), ProgramShortcut.ForSeparator(), new ProgramShortcut { FilePath = "App!Id", isWindowsApp = true } })
        {
            Assert.False(ps.NoteTrail());
            Assert.False(ps.Follow());
        }
    }

    [Theory] // The name it was given with the file goes with the file; one of the user's stays.
    [InlineData("Report v1", "Report v2")]
    [InlineData("My report", "My report")]
    public void AnEntryGoesWithItsFile(string called, string after)
    {
        var entry = ProgramShortcut.ForPath(Write("Report v1.docx"));
        entry.name = called;
        Assert.True(entry.NoteTrail());
        Assert.False(entry.NoteTrail());
        Assert.False(entry.Follow());
        File.Move(entry.FilePath, At("Report v2.docx"));
        Assert.True(entry.Follow());
        Assert.Equal((At("Report v2.docx"), after), (entry.FilePath, entry.name));
    }

    [Fact] // An update sets the program aside, puts the new one in its place and deletes the old one.
    public void AProgramThatComesBackToItsPlaceIsFoundThere()
    {
        string app = Write("App", "app.exe"), aside = At("App.old", "app.exe");
        var entry = ProgramShortcut.ForPath(app);
        entry.NoteTrail();
        Directory.Move(At("App"), At("App.old"));
        Assert.True(entry.Follow());
        Assert.Equal((aside, app), (entry.FilePath, entry.Before));

        Write("App", "app.exe");
        Assert.False(entry.Follow());
        Directory.Delete(At("App.old"), true);
        Assert.True(entry.Follow());
        Assert.Equal((app, null), (entry.FilePath, entry.Before));
        Assert.True(entry.NoteTrail());
        Assert.False(entry.Follow());
    }

    [Fact]
    public void AnImportedGroupIsNotLedAnywhere()
    {
        using var icon = new System.Drawing.Bitmap(32, 32);
        string elsewhere = Write("other.exe");
        var hostile = new Category { Name = "Hostile", ShortcutList = [new() { FilePath = At("nothing.exe"), name = "App", Trail = FileTrail.Of(elsewhere), Before = elsewhere }] };
        hostile.CreateConfig(icon);
        string name = GroupTransfer.ImportFolder(Path.Combine(Paths.ConfigPath, "Hostile"));
        var entry = new Category(Path.Combine(Paths.ConfigPath, name)).ShortcutList[0];
        Assert.Equal((null, null), (entry.Trail, entry.Before));
        Assert.False(entry.Follow());
    }

    [Fact]
    public void AnExportedGroupSaysNothingOfTheDrive()
    {
        using var icon = new System.Drawing.Bitmap(32, 32);
        var saved = new Category { Name = "Shared", ShortcutList = [ProgramShortcut.ForPath(Write("a.txt"))] };
        saved.CreateConfig(icon);
        GroupTransfer.Export("Shared", At("shared.tbg"));
        string name = GroupTransfer.ImportFile(At("shared.tbg"));

        Assert.NotNull(new Category(Path.Combine(Paths.ConfigPath, "Shared")).ShortcutList[0].Trail);
        using var zip = System.IO.Compression.ZipFile.OpenRead(At("shared.tbg"));
        using var config = new StreamReader(zip.GetEntry("ObjectData.xml").Open());
        string text = config.ReadToEnd();
        Assert.DoesNotContain("Trail", text);
        Assert.DoesNotContain("Before", text);
        Assert.Contains("a.txt", text);
        Assert.Single(new Category(Path.Combine(Paths.ConfigPath, name)).ShortcutList);
    }

    [Fact] // The panel finds out late, and what the editor saved meanwhile stays.
    public void OnlyWhereTheFilesAreIsSaved()
    {
        const string group = "Trails";
        string folder = Path.Combine(Paths.ConfigPath, group);
        using var icon = new System.Drawing.Bitmap(32, 32);
        string file = Write("a.txt"), other = Write("b.txt");
        var saved = new Category { Name = group, ShortcutList = [ProgramShortcut.ForPath(file), ProgramShortcut.ForPath(other)] };
        saved.CreateConfig(icon);
        Assert.All(new Category(folder).ShortcutList, ps => Assert.NotNull(ps.Trail));

        var shown = new Category(folder).ShortcutList[0].Copy();
        File.Move(file, At("c.txt"));
        Assert.True(shown.Follow());
        saved.ShortcutList[1].name = "Mine";
        saved.ShortcutList.Reverse();
        Directory.Delete(folder, true);
        saved.CreateConfig(icon);

        Category.SaveTrails(group, [(file, shown)]);
        var now = new Category(folder).ShortcutList;
        Assert.Equal(new[] { (other, "Mine"), (At("c.txt"), "c") }, new[] { (now[0].FilePath, now[0].name), (now[1].FilePath, now[1].name) });
    }
}
