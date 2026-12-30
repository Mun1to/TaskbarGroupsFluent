using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

// A group's icon on the desktop, on a desktop of its own.
[Collection("Paths")]
public class DesktopShortcutTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-desktop-").FullName;
    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;
    private readonly string _desktop;

    public DesktopShortcutTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(Path.Combine(_home, "Shortcuts")).FullName;
        _desktop = Directory.CreateDirectory(Path.Combine(_home, "Desktop")).FullName;
        Environment.SetEnvironmentVariable("TBGF_DESKTOP_DIR", _desktop);
    }

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        Environment.SetEnvironmentVariable("TBGF_DESKTOP_DIR", null);
        try { Directory.Delete(_home, true); } catch { }
    }

    private static Category Make(string name)
    {
        var group = new Category { Name = name, ShortcutList = new List<ProgramShortcut>() };
        using var icon = new Bitmap(64, 64);
        group.CreateConfig(icon);
        return group;
    }

    private string[] OnDesktop() => Directory.GetFiles(_desktop).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();
    private static string[] Icons() => Directory.GetFiles(Paths.DesktopIconsPath, "*.ico");

    [Fact]
    public void AGroupIsPutThereOnceAndOpensAsThePinnedOneDoes()
    {
        var group = Make("My Games");
        Make("My");
        DesktopShortcut.Add(group);
        DesktopShortcut.Add(group);

        Assert.Equal(new[] { "My Games.lnk" }, OnDesktop());
        Assert.Equal(Path.Combine(_desktop, "My Games.lnk"), Assert.Single(DesktopShortcut.Of("my games")));
        Assert.Empty(DesktopShortcut.Of("My"));
        ShellLink.ReadShortcut(Path.Combine(_desktop, "My Games.lnk"), out string target, out string arguments, out string appId);
        ShellLink.ReadShortcut(Paths.ShortcutFileFor("My Games"), out string pinned, out string same, out string id);
        Assert.Equal((pinned, same, id), (target, arguments, appId));
        Assert.Single(Icons());
    }

    [Fact]
    public void AnotherFileOfThatNameIsLeftAlone()
    {
        File.WriteAllText(Path.Combine(_desktop, "Games.lnk"), "mine");
        DesktopShortcut.Add(Make("Games"));

        Assert.Equal(new[] { "Games (2).lnk", "Games.lnk" }, OnDesktop());
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_desktop, "Games.lnk")));
        Assert.Equal(Path.Combine(_desktop, "Games (2).lnk"), Assert.Single(DesktopShortcut.Of("Games")));
    }

    [Fact]
    public void ItFollowsTheNameAndTheIconOfItsGroup()
    {
        var group = Make("Games");
        DesktopShortcut.Add(group);
        string first = Assert.Single(Icons());

        // Another icon and the same name: a file Windows has not seen, and the old one gone.
        DesktopShortcut.Renew("Games", group);
        string second = Assert.Single(Icons());
        Assert.NotEqual(first, second);
        Assert.Equal(new[] { "Games.lnk" }, OnDesktop());

        var renamed = Make("Play");
        DesktopShortcut.Renew("Games", renamed);
        Assert.Equal(new[] { "Play.lnk" }, OnDesktop());
        Assert.Empty(DesktopShortcut.Of("Games"));
        Assert.Single(DesktopShortcut.Of("Play"));

        DesktopShortcut.Renew("Play", Make("PLAY"));
        Assert.Equal(new[] { "PLAY.lnk" }, OnDesktop());
    }

    [Fact]
    public void ANameTheUserGaveItStays()
    {
        DesktopShortcut.Add(Make("Games"));
        File.Move(Path.Combine(_desktop, "Games.lnk"), Path.Combine(_desktop, "Friday night.lnk"));

        DesktopShortcut.Renew("Games", Make("Play"));

        Assert.Equal(new[] { "Friday night.lnk" }, OnDesktop());
        Assert.Single(DesktopShortcut.Of("Play"));
    }

    [Fact]
    public void AGroupThatIsNotThereIsNotPutThereByAChange()
    {
        DesktopShortcut.Renew("Games", Make("Games"));
        Assert.Empty(OnDesktop());
    }

    [Fact] // The folder of the shortcuts and the taskbar's are not the desktop, nor is one inside it.
    public void OnlyAShortcutOnTheDesktopCountsAsOne()
    {
        string link = Path.Combine(_desktop, "Games.lnk");
        Assert.Equal(link, ClickSource.OnDesktop(link));
        Assert.Equal(link.ToUpperInvariant(), ClickSource.OnDesktop(link.ToUpperInvariant()));
        Assert.Null(ClickSource.OnDesktop(Paths.ShortcutFileFor("Games")));
        Assert.Null(ClickSource.OnDesktop(Path.Combine(_desktop, "Work", "Games.lnk")));
        Assert.Null(ClickSource.OnDesktop(null));
        Assert.Null(ClickSource.OnDesktop(""));
        string shared = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        Assert.NotNull(ClickSource.OnDesktop(Path.Combine(shared, "Games.lnk")));
    }

    [Fact] // A desktop kept on a share that is off.
    public void ADesktopThatIsNotThereHoldsNothing()
    {
        var group = Make("Work");
        Environment.SetEnvironmentVariable("TBGF_DESKTOP_DIR", Path.Combine(_home, "off"));
        Assert.Empty(DesktopShortcut.Of("Work"));
        DesktopShortcut.Renew("Work", group);
        Assert.ThrowsAny<IOException>(() => DesktopShortcut.Add(group));
    }
}
