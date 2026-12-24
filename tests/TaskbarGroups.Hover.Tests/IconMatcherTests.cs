using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using TaskbarGroups.Core;
using TaskbarGroups.Hover;
using Xunit;

// Issues #45 and #46: on a taskbar brought back from Windows 10 a group is told by its
// icon, and two groups with the icon they are given when nobody picks one, a letter on
// a blue square, were taken for each other; and with a panel open, whose shadow falls
// on the taskbar, none was told at all.
//
// The taskbar here is drawn in memory: nothing on screen is read.
public sealed class IconMatcherTests : IDisposable
{
    private const int Thick = 80, Button = 98, Side = 48;   // the taskbar of those issues, at 200%
    private static readonly Color Dark = Color.FromArgb(30, 34, 38);

    private readonly string _home = Directory.CreateTempSubdirectory("tbg-icons-").FullName;
    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;
    private readonly string _pins = Environment.GetEnvironmentVariable("TBGF_PINNED_DIR");
    private readonly string _temp = Environment.GetEnvironmentVariable("TMP");

    public IconMatcherTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(Path.Combine(_home, "Shortcuts")).FullName;
        Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", Directory.CreateDirectory(Path.Combine(_home, "pins")).FullName);
        // The watcher notes what it sees there.
        Environment.SetEnvironmentVariable("TMP", _home);

        Group("One", Letter("1"));
        Group("Two", Letter("D"));
        Group("Games", Gamepad());
        Group("Flat", Flat(Color.FromArgb(70, 80, 160)));
    }

    public void Dispose()
    {
        IconMatcher.PictureForTests = null;
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", _pins);
        Environment.SetEnvironmentVariable("TMP", _temp);
        try { Directory.Delete(_home, true); } catch { }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.8)]    // measured on the taskbar of issue #46 with a panel open
    [InlineData(0.7)]
    public void AGroupIsToldByItsIconInTheShadowOfAPanelToo(double light)
    {
        Taskbar(light, "One", "Two", "Games");
        Assert.Equal("One", Under(0, "One", "Two", "Games"));
        Assert.Equal("Two", Under(1, "One", "Two", "Games"));
        Assert.Equal("Games", Under(2, "One", "Two", "Games"));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.8)]
    public void TheIconOfAGroupNotKnownIsNotTakenForAnothers(double light)
    {
        Taskbar(light, "One", "Two", "Games");
        Assert.Null(Under(0, "Two", "Games"));
        Assert.Null(Under(1, "One", "Games"));
    }

    [Fact] // A dark icon, or a flat one, must not be seen where there is only taskbar or somebody else's colour.
    public void AnEmptyOrDarkerPlaceIsNobodysIcon()
    {
        Taskbar(1, "One", null, "Two");
        Assert.Null(Under(1, "Games", "Flat"));

        using (var g = Graphics.FromImage(_bar)) g.Clear(Color.FromArgb(48, 55, 110));  // "Flat" at 0.69
        Assert.Null(Under(1, "Flat"));
    }

    [Fact] // What was under the cursor can be on its way out, and the cursor will not move again.
    public void ACursorAtRestIsLookedAtAgain()
    {
        Pin("One");
        Pin("Two");
        using var watcher = new TaskbarWatcher();
        TaskbarWatcher.GroupButton Look(bool pressed = false) => watcher.MatchByIcon(At(1), 0, Bar, pressed);

        Taskbar(1, "One", null, "Two");
        Look();
        Thread.Sleep(120);
        Assert.Null(Look());

        Taskbar(1, "One", "Two", null);
        Thread.Sleep(900);
        Assert.Equal("Two", Look()?.Group);
    }

    [Fact] // It is not free: a cursor left on some other app's icon must not keep it looking.
    public void ButOnlyACoupleOfTimes()
    {
        Pin("Two");
        using var watcher = new TaskbarWatcher();
        Taskbar(1, "One", null, "Two");
        // Two pictures a look: this thick, it is first taken for a taskbar with two rows.
        int pictures = 0;
        IconMatcher.PictureForTests = area => { pictures++; return _bar.Clone(area, PixelFormat.Format32bppArgb); };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 3500)
        {
            watcher.MatchByIcon(At(1), 0, Bar, false);
            Thread.Sleep(20);
        }
        Assert.InRange(pictures, 2, 3 * 2);
    }

    [Fact]
    public void ButNotAfterARightClickWhichAsksForTheTaskbarsMenu()
    {
        Pin("Two");
        using var watcher = new TaskbarWatcher();
        Taskbar(1, "One", null, "Two");
        watcher.MatchByIcon(At(1), 0, Bar, false);
        Thread.Sleep(120);
        Assert.Null(watcher.MatchByIcon(At(1), 0, Bar, false));

        watcher.MatchByIcon(At(1), 0, Bar, true);
        Taskbar(1, "One", "Two", null);
        Thread.Sleep(900);
        Assert.Null(watcher.MatchByIcon(At(1), 0, Bar, false));
    }

    // Issue #48: every small move over the icon counted as leaving the group and coming
    // back to it, so its panel was asked for again, and it flickered.
    [Fact]
    public void AGroupIsNotLeftByMovingWithinItsButton()
    {
        Pin("One");
        Pin("Two");
        using var watcher = new TaskbarWatcher();
        Taskbar(1, "One", "Two", "Games");
        string Look(int x) => watcher.MatchByIcon(new POINT { X = x, Y = Thick / 2 }, 0, Bar, false)?.Group;

        int two = At(1).X;
        Look(two);
        Thread.Sleep(120);
        Assert.Equal("Two", Look(two));

        Assert.Equal("Two", Look(two - 10));
        Assert.Equal("Two", Look(two - Thick / 2 + 4));     // its edge, where the report has it
        Thread.Sleep(120);
        Assert.Equal("Two", Look(two - Thick / 2 + 4));

        Assert.Null(Look(At(0).X));                         // and out of it, it is left at once
        Thread.Sleep(120);
        Assert.Equal("One", Look(At(0).X));
    }

    [Fact] // What is under the mouse can change without it leaving: the taskbar makes room.
    public void ButItIsLookedAtAgainWhenTheMouseStops()
    {
        Pin("One");
        Pin("Two");
        using var watcher = new TaskbarWatcher();
        Taskbar(1, "One", "Two");
        watcher.MatchByIcon(At(1), 0, Bar, false);
        Thread.Sleep(120);
        Assert.Equal("Two", watcher.MatchByIcon(At(1), 0, Bar, false)?.Group);

        Taskbar(1, "Two", "One");
        POINT near = At(1) with { X = At(1).X + 6 };
        watcher.MatchByIcon(near, 0, Bar, false);
        Thread.Sleep(120);
        Assert.Equal("One", watcher.MatchByIcon(near, 0, Bar, false)?.Group);
    }

    private Bitmap _bar;
    private static RECT Bar => new() { Right = Button * 5, Bottom = Thick };
    private static POINT At(int button) => new() { X = Button * (button + 1) + Button / 2, Y = Thick / 2 };

    private string Under(int button, params string[] known)
        => IconMatcher.GroupAt(At(button), Bar, known.Select(g => new PinnedGroup { GroupName = g, LinkName = g }).ToArray(), 192)?.Group;

    /// <summary>A taskbar with these groups side by side, or a gap, in a shadow darker away from the edge.</summary>
    private void Taskbar(double light, params string[] groups)
    {
        _bar?.Dispose();
        _bar = new Bitmap(Bar.Width, Bar.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(_bar))
        {
            g.Clear(Dark);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] is null) continue;
                using var icon = new Bitmap(Path.Combine(Paths.ConfigPath, groups[i], "GroupImage.png"));
                g.DrawImage(icon, At(i).X - Side / 2, (Thick - Side) / 2, Side, Side);
            }
            if (light < 1)
                using (var shadow = new LinearGradientBrush(new Rectangle(0, -1, 10, Thick + 2), Shadow(1.05 - light), Shadow(0.95 - light), 90f))
                    g.FillRectangle(shadow, 0, 0, _bar.Width, _bar.Height);
        }
        IconMatcher.PictureForTests = area => _bar.Clone(area, PixelFormat.Format32bppArgb);

        static Color Shadow(double much) => Color.FromArgb((int)(255 * Math.Clamp(much, 0, 1)), 0, 0, 0);
    }

    /// <summary>What Windows does to pin a group: keep a copy of its shortcut.</summary>
    private void Pin(string group)
        => File.Copy(Paths.ShortcutFileFor(group), Path.Combine(_home, "pins", group + ".lnk"));

    private static void Group(string name, Bitmap icon)
    {
        using (icon) new Category { Name = name, ShortcutList = new() }.CreateConfig(icon);
    }

    /// <summary>As the editor draws it for a group without an icon of its own.</summary>
    private static Bitmap Letter(string letter)
    {
        var icon = new Bitmap(128, 128);
        using var g = Graphics.FromImage(icon);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(0, 120, 212));
        using var font = new Font("Segoe UI", 56, FontStyle.Bold, GraphicsUnit.Pixel);
        SizeF size = g.MeasureString(letter, font);
        g.DrawString(letter, font, Brushes.White, (128 - size.Width) / 2, (128 - size.Height) / 2);
        return icon;
    }

    /// <summary>Hardly brighter than the taskbar itself, with a few bright buttons.</summary>
    private static Bitmap Gamepad()
    {
        var icon = new Bitmap(128, 128);
        using var g = Graphics.FromImage(icon);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var body = new SolidBrush(Color.FromArgb(72, 52, 92));
        g.FillEllipse(body, 6, 30, 116, 70);
        g.FillEllipse(body, 6, 60, 40, 50);
        g.FillEllipse(body, 82, 60, 40, 50);
        using var bright = new SolidBrush(Color.FromArgb(150, 160, 230));
        g.FillEllipse(bright, 28, 46, 20, 20);
        g.FillEllipse(bright, 44, 72, 14, 14);
        g.FillEllipse(bright, 70, 72, 14, 14);
        g.FillEllipse(Brushes.IndianRed, 90, 44, 12, 12);
        g.FillEllipse(Brushes.SeaGreen, 80, 54, 12, 12);
        return icon;
    }

    private static Bitmap Flat(Color colour)
    {
        var icon = new Bitmap(128, 128);
        using var g = Graphics.FromImage(icon);
        g.Clear(colour);
        return icon;
    }
}
