using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

// Windows 11 gives a white page with a folded corner for an app it has no icon of. It used to
// be saved as the app's icon and stay for good: a game picked while Steam was still putting it
// there, or a Store app with somebody's shortcut to it in the Start menu.
[Collection("Paths")]
public class BlankPageTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-blank-").FullName;
    private readonly string _config = Paths.ConfigPath;

    public BlankPageTests() => Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "config")).FullName;

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        try { Directory.Delete(_home, true); } catch { }
    }

    // The page as Windows draws it at 256: measured on the one it gave for Spotify.
    private static Bitmap Page(int side = 256, Color? paper = null)
    {
        var bmp = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        float k = side / 256f;
        PointF P(float x, float y) => new(x * k, y * k);
        var outline = new[] { P(46, 18), P(162, 18), P(210, 67), P(210, 237), P(46, 237) };
        using var white = new SolidBrush(paper ?? Color.FromArgb(249, 249, 249));
        using var grey = new Pen(Color.FromArgb(120, 121, 118), 3 * k);
        g.FillPolygon(white, outline);
        g.DrawPolygon(grey, outline);
        g.DrawLines(grey, new[] { P(162, 18), P(162, 67), P(210, 67) });
        return bmp;
    }

    private static Bitmap Drawn(Action<Graphics> draw)
    {
        var bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        draw(g);
        return bmp;
    }

    [Theory]
    [InlineData(256)]
    [InlineData(96)]
    [InlineData(48)]
    public void ThePageIsKnownAtAnySize(int side)
    {
        using var page = Page(side);
        Assert.True(AppCatalog.IsBlankPage(page));
    }

    [Fact]
    public void AnIconThatOnlyLooksLikeItIsNot()
    {
        using var blue = Page(paper: Color.FromArgb(40, 90, 200));
        using var tile = Drawn(g => g.FillRectangle(Brushes.White, 20, 20, 216, 216));
        using var sheet = Drawn(g => g.FillRectangle(Brushes.White, 46, 18, 164, 219));   // no folded corner
        using var written = Page();
        using (var g = Graphics.FromImage(written))
            for (int y = 90; y < 220; y += 14) g.FillRectangle(Brushes.Black, 66, y, 124, 7);
        using var nothing = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
        using var missing = new Bitmap(Category.GetErrorImage());
        Assert.All(new[] { blue, tile, sheet, written, nothing, missing }, icon => Assert.False(AppCatalog.IsBlankPage(icon)));
    }

    private static (Category Group, string Icon) Saved(ProgramShortcut entry, Bitmap icon)
    {
        var group = new Category { Name = "Games", ShortcutList = new List<ProgramShortcut> { entry } };
        string path = group.generateCachePath(entry);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        icon.Save(path, ImageFormat.Png);
        return (group, path);
    }

    [Fact] // So the panel asks Windows for it again, instead of showing the page for ever.
    public void APageSavedForAnAppIsNoIcon()
    {
        var app = new ProgramShortcut { FilePath = "steam://rungameid/0", isWindowsApp = true };
        using var page = Page();
        Assert.Null(Saved(app, page).Group.CachedIcon(app));

        using var real = Drawn(g => g.FillEllipse(Brushes.Crimson, 10, 10, 236, 236));
        using var shown = Saved(app, real).Group.CachedIcon(app);
        Assert.NotNull(shown);
    }

    [Fact] // It is the right icon of a file no program opens, and of an entry it was picked for.
    public void AFileKeepsItsPage()
    {
        using var page = Page();
        var file = new ProgramShortcut { FilePath = Path.Combine(_home, "notes.zzz") };
        using var shown = Saved(file, page).Group.CachedIcon(file);
        Assert.NotNull(shown);
    }

    [Fact] // Found there from before, it goes the next time the icon is asked for.
    public void ThePageIsNotLeftSaved()
    {
        var app = new ProgramShortcut { FilePath = "steam://rungameid/0", isWindowsApp = true };
        using var page = Page();
        var (group, path) = Saved(app, page);
        using var again = group.loadImageCache(app);
        Assert.NotNull(again);
        using var kept = File.Exists(path) ? new Bitmap(new MemoryStream(File.ReadAllBytes(path))) : null;
        Assert.False(kept is not null && AppCatalog.IsBlankPage(kept));
    }

    // An .ico of one PNG: the header, its single entry and the picture.
    private string IconFile(Color color)
    {
        using var picture = Drawn(g => g.Clear(color));
        using var png = new MemoryStream();
        picture.Save(png, ImageFormat.Png);
        string path = Path.Combine(_home, "game.ico");
        using var file = new BinaryWriter(File.Create(path));
        file.Write(new byte[] { 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 1, 0, 32, 0 });
        file.Write((int)png.Length);
        file.Write(22);
        file.Write(png.ToArray());
        return path;
    }

    [Fact] // Steam's .url names the icon, and Windows gave the page all the same.
    public void AGameTakesTheIconItsLinkNames()
    {
        string menu = Directory.CreateDirectory(Path.Combine(_home, "Programs", "Steam")).Parent.FullName;
        File.WriteAllLines(Path.Combine(menu, "Steam", "A game.url"), new[]
        {
            "[InternetShortcut]", "IDList=", "IconIndex=0", "URL=steam://rungameid/730", "IconFile=" + IconFile(Color.Crimson),
        });

        using var icon = AppCatalog.GetIconOfTheLink("steam://rungameid/730", 256, menu);
        Assert.Equal(Color.Crimson.ToArgb(), icon.GetPixel(128, 128).ToArgb());

        Assert.Null(AppCatalog.GetIconOfTheLink("steam://rungameid/73", 256, menu));
        Assert.Null(AppCatalog.GetIconOfTheLink(@"C:\Apps\editor.exe", 256, menu));
        Assert.Null(AppCatalog.GetIconOfTheLink("steam://rungameid/730", 256, Path.Combine(_home, "none"), ""));
    }

    [Fact]
    public void AShortcutToAStoreAppDoesNotStandForIt()
    {
        static AppCatalogEntry E(string name, string id, bool shortcut) => new() { DisplayName = name, LaunchId = id, IsShortcutToIt = shortcut };
        var list = AppCatalog.WithoutShortcutsToThem(new List<AppCatalogEntry>
        {
            E("My key", "Music_1!App", true), E("Music", "music_1!App", false),
            E("Gone", "Other_1!App", true), E("Editor", @"C:\Apps\editor.exe", false),
        });
        Assert.Equal(new[] { "Music", "Gone", "Editor" }, list.Select(e => e.DisplayName));
    }
}
