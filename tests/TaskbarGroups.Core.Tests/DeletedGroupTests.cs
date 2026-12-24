using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using TaskbarGroups.Core;
using Xunit;

// Issues #44 and #45: a group deleted, and then made again or brought back from the
// Recycle Bin, with its button on the taskbar all along.
[Collection("Paths")]
public class DeletedGroupTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-deleted-").FullName;
    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;
    private readonly string _pins = Environment.GetEnvironmentVariable("TBGF_PINNED_DIR");

    public DeletedGroupTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(Path.Combine(_home, "Shortcuts")).FullName;
        Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", Directory.CreateDirectory(Path.Combine(_home, "pins")).FullName);
    }

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", _pins);
        try { Directory.Delete(_home, true); } catch { }
    }

    private static Category Make(string name)
    {
        var group = new Category { Name = name, ShortcutList = new List<ProgramShortcut>() };
        using var icon = new Bitmap(64, 64);
        group.CreateConfig(icon);
        return group;
    }

    [Fact]
    public void AGroupMadeAgainIsKnownAtOnceThoughNoShortcutChanged()
    {
        Make("Tools");
        ShellLink.InstallShortcut(Path.Combine(_home, "TaskbarGroups.Background.exe"), Category.AppIdPrefix + "Tools", "Tools",
            _home, Path.Combine(_home, "icon.ico"), Path.Combine(_home, "pins", "Tools.lnk"), "Tools");
        var cache = new PinnedGroupsCache(TimeSpan.FromHours(1));
        Assert.Single(cache.Read());

        Thread.Sleep(20);
        Directory.Delete(Path.Combine(Paths.ConfigPath, "Tools"), true);
        Assert.Empty(cache.Read());

        Thread.Sleep(20);
        Make("Tools");
        Assert.Single(cache.Read());
    }

    [Fact]
    public void AGroupBroughtBackGetsItsShortcutAgain()
    {
        Make("Tools");
        string shortcut = Paths.ShortcutFileFor("Tools");
        DateTime written = File.GetLastWriteTimeUtc(shortcut);

        var back = new Category(Path.Combine(Paths.ConfigPath, "Tools"));
        back.EnsureShortcut();
        Assert.Equal(written, File.GetLastWriteTimeUtc(shortcut));   // there already: left alone

        File.Delete(shortcut);
        back.EnsureShortcut();
        Assert.True(ShellLink.TryReadPinnedShortcut(shortcut, requireArguments: true, out _, out string arguments, out string appId));
        Assert.Equal("Tools", arguments.Trim('"'));
        Assert.Equal(Category.AppIdPrefix + "Tools", appId);
    }
}
