using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

// An entry whose app is gone: told apart from those that are there, and taken out when asked.
[Collection("Paths")]
public class MissingAppTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-missing-").FullName;
    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;

    public MissingAppTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(Path.Combine(_home, "Shortcuts")).FullName;
    }

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        try { Directory.Delete(_home, true); } catch { }
    }

    private static ProgramShortcut App(string path, string name = "") => new() { FilePath = path, name = name };

    private static Category Save(string name, params ProgramShortcut[] entries)
    {
        var group = new Category { Name = name, ShortcutList = new List<ProgramShortcut>(entries) };
        using var icon = new Bitmap(64, 64);
        group.CreateConfig(icon);
        return new Category(Path.Combine(Paths.ConfigPath, name));
    }

    [Fact]
    public void AFileOrAFolderIsMissingWhenItIsNotThere()
    {
        string file = Path.Combine(_home, "app.exe");
        Assert.False(Category.TargetExists(App(file)));
        File.WriteAllText(file, "");
        Assert.True(Category.TargetExists(App(file)));
        Assert.True(Category.TargetExists(App(_home)));
        Assert.False(Category.TargetExists(App(Path.Combine(_home, "no folder"))));
        Assert.True(Category.TargetExists(ProgramShortcut.ForSeparator("More")));
        // Windows finds these on its own.
        Assert.True(Category.TargetExists(App("https://example.com/")));
        Assert.True(Category.TargetExists(App("steam://rungameid/440")));
        Assert.False(Category.TargetExists(App("")));
    }

    [Fact] // With its drive away, an app has no icon to give: it takes the one it had to the new name.
    public void ARenamedGroupKeepsTheIconsOfWhatIsNotThere()
    {
        string file = Path.Combine(_home, "app.txt");
        File.WriteAllText(file, "");
        var group = Save("Work", App(file, "App"), App(Path.Combine(_home, "never.exe"), "Never"));
        string icon = group.generateCachePath(group.ShortcutList[0]), never = group.generateCachePath(group.ShortcutList[1]);
        Assert.True(File.Exists(icon));
        Assert.False(File.Exists(never));
        byte[] had = File.ReadAllBytes(icon);
        File.Delete(file);

        Category.BringIcons("Work", "Job");
        group = Save("Job", [.. group.ShortcutList]);
        Assert.Equal(had, File.ReadAllBytes(group.generateCachePath(group.ShortcutList[0])));
        Assert.False(File.Exists(group.generateCachePath(group.ShortcutList[1])));
        Category.BringIcons("Job", "job");
        Category.BringIcons("Not there", "Job");
    }

    [Fact]
    public void AGroupInsideAnotherIsMissingOnceItIsDeleted()
    {
        Save("Inner");
        var entry = ProgramShortcut.ForGroup("Inner");
        Assert.True(Category.TargetExists(entry));
        Directory.Delete(Path.Combine(Paths.ConfigPath, "Inner"), true);
        Assert.False(Category.TargetExists(entry));
    }

    [Fact] // One of these wrongly taken for gone would go dim in somebody's panel.
    public void EveryAppOfWindowsListIsThereAndAnUninstalledOneIsNot()
    {
        var apps = AppCatalog.Enumerate();
        Assert.NotEmpty(apps);
        Assert.Empty(apps.Where(a => !AppCatalog.Has(a.LaunchId)).Select(a => a.LaunchId));
        Assert.False(AppCatalog.Has("Contoso.NeverInstalled_8wekyb3d8bbwe!App"));
        Assert.False(Category.TargetExists(new ProgramShortcut { FilePath = "Contoso.NeverInstalled_8wekyb3d8bbwe!App", isWindowsApp = true }));
    }

    [Fact]
    public void TakingOneOutLeavesTheRestAsTheyWere()
    {
        var group = Save("Work", App("C:\\gone\\a.exe", "A"), App("C:\\gone\\b.exe", "B"), App("C:\\gone\\c.exe", "C"));
        Assert.True(group.RemoveAndSave(group.ShortcutList[1]));
        Assert.False(group.RemoveAndSave(App("C:\\gone\\b.exe", "B")));
        Assert.Equal("A,C", Saved("Work"));
    }

    private static string Saved(string group)
        => string.Join(",", new Category(Path.Combine(Paths.ConfigPath, group)).ShortcutList.Select(s => s.name));

    [Fact]
    public void ItGoesBackWhereItWas()
    {
        var group = Save("Work", App("C:\\gone\\a.exe", "A"), App("C:\\gone\\b.exe", "B"), App("C:\\gone\\c.exe", "C"));
        var gone = group.ShortcutList[1];
        group.RemoveAndSave(gone);
        group.PutBackAndSave(gone, 1);
        Assert.Equal("A,B,C", Saved("Work"));
    }

    [Fact]
    public void AGroupThatCannotBeSavedStaysAsItWas()
    {
        var group = Save("Work", App("C:\\gone\\a.exe", "A"), App("C:\\gone\\b.exe", "B"));
        using (File.Open(Path.Combine(Paths.ConfigPath, "Work", "ObjectData.xml"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => group.RemoveAndSave(group.ShortcutList[0]));
        Assert.Equal(new[] { "A", "B" }, group.ShortcutList.Select(s => s.name));
        Assert.Equal("A,B", Saved("Work"));
    }

    [Fact]
    public void AnAppThatIsGoneKeepsTheIconItHad()
    {
        string file = Path.Combine(_home, "app.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), file);
        var group = Save("Work", App(file, "Notes"));
        string icon = Directory.GetFiles(Path.Combine(Paths.ConfigPath, "Work"), "*.png", SearchOption.AllDirectories).Single(f => f.Contains("Icons"));
        byte[] had = File.ReadAllBytes(icon);

        File.Delete(file);
        group.cacheIcons();
        Assert.Equal(had, File.ReadAllBytes(icon));
    }
}
