using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TaskbarGroups.Core;
using Xunit;

// Issues #50 and #51: the icon of a group, or of an app in it, out of an .svg or out of a
// library of icons.
public class PickedIconFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tbg-picked-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Svg(string text)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllText(path, text);
        return path;
    }

    private static void Is(Color expected, Color actual)
    {
        Assert.InRange(actual.A, expected.A - 2, expected.A + 2);
        if (expected.A == 0) return;
        Assert.InRange(actual.R, expected.R - 2, expected.R + 2);
        Assert.InRange(actual.G, expected.G - 2, expected.G + 2);
        Assert.InRange(actual.B, expected.B - 2, expected.B + 2);
    }

    [Fact] // A 24-pixel drawing comes out sharp at the size it is needed, not blown up.
    public void AnSvgIsDrawnAtTheSizeItIsNeeded()
    {
        string path = Svg("""
            <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">
              <rect x="6" y="6" width="12" height="12" fill="#cc2200"/>
            </svg>
            """);
        using Bitmap icon = PickedIcon.Load(path, 0, 240);
        Assert.Equal(new Size(240, 240), icon.Size);
        Is(Color.FromArgb(0xCC, 0x22, 0x00), icon.GetPixel(120, 120));
        Is(Color.FromArgb(0xCC, 0x22, 0x00), icon.GetPixel(61, 61));
        Is(Color.Transparent, icon.GetPixel(58, 58));

        using Bitmap small = PickedIcon.Load(path);
        Assert.Equal(PickedIcon.StoredSize, small.Width);
    }

    [Fact]
    public void AnSvgWithoutASizeOfItsOwnKeepsItsShape()
    {
        using Bitmap icon = PickedIcon.Load(Svg("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="10 10 40 20"><rect x="10" y="10" width="40" height="20" fill="#00f"/></svg>
            """), 0, 200);
        Assert.Equal(new Size(200, 100), icon.Size);
        Is(Color.Blue, icon.GetPixel(2, 2));
        Is(Color.Blue, icon.GetPixel(197, 97));

        // As the icon of a group nothing of it is cut off.
        using Bitmap square = PickedIcon.Square(icon);
        Assert.Equal(new Size(200, 200), square.Size);
        Is(Color.Blue, square.GetPixel(2, 100));
        Is(Color.Transparent, square.GetPixel(100, 20));
    }

    [Fact] // What drawing programs write: styles by class, and names declared at the top.
    public void AnSvgFromADrawingProgramIsRead()
    {
        using Bitmap icon = PickedIcon.Load(Svg("""
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd" [
              <!ENTITY ns_svg "http://www.w3.org/2000/svg">
            ]>
            <svg version="1.1" xmlns="&ns_svg;" viewBox="0 0 10 10">
              <style type="text/css">.st0{fill:#118833;}</style>
              <defs><linearGradient id="g"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#fff"/></linearGradient></defs>
              <rect class="st0" width="10" height="5"/><rect y="5" width="10" height="5" fill="url(#g)"/>
            </svg>
            """), 0, 100);
        Is(Color.FromArgb(0x11, 0x88, 0x33), icon.GetPixel(50, 20));
        Is(Color.White, icon.GetPixel(50, 80));
    }

    // Choosing an icon must not connect to anything, nor read other files.
    [Theory]
    [InlineData("<image width='9' height='9' xlink:href='WEB/f.png'/>")]
    [InlineData("<image width='9' height='9' href=' WEB/f.png'/>")]
    [InlineData("<image width='9' height='9' xml:base='WEB/' href='#f'/>")]
    [InlineData("<image width='9' height='9' xlink:href='FILE'/>")]
    [InlineData("<use xlink:href='WEB/g.svg#a'/>")]
    [InlineData("<filter id='f'><feImage xlink:href='WEB/f.png'/></filter><rect width='9' height='9' filter='url(#f)'/>")]
    [InlineData("<rect width='1' height='1' fill='url(WEB/g.svg#a)'/>")]
    [InlineData("<rect width='1' height='1' style=\"fill: URL( 'WEB/g.svg#a' )\"/>")]
    [InlineData("<rect width='1' height='1' style='fill:u\\72l(WEB/g.svg#a)'/>")]
    [InlineData("<style>@import url(\"WEB/d.css\");</style>")]
    [InlineData("<style>@import 'WEB/d.css'</style>")]
    [InlineData("<style>@\\69mport 'WEB/d.css';</style>")]
    [InlineData("<style>@font-face{font-family:x;src:url(WEB/e.woff)}</style><text y='1' font-size='1' font-family='x'>a</text>")]
    [InlineData("<style>.a{fill:url(WEB/g.svg#a)}</style><rect class='a' width='1' height='1'/>")]
    [InlineData("<image width='9' height='9' href='data:image/svg+xml,NESTED'/>")]
    public void NothingAnSvgPointsAtIsFetched(string inside)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            string web = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
            string other = Path.Combine(_root, "other.png");
            using (var red = new Bitmap(10, 10))
            {
                using (var g = Graphics.FromImage(red)) g.Clear(Color.Red);
                red.Save(other);
            }
            inside = inside.Replace("NESTED", Uri.EscapeDataString(Drawing("<image width='9' height='9' xlink:href='WEB/n.png'/>")))
                .Replace("WEB", web).Replace("FILE", new Uri(other).AbsoluteUri);
            string text = $"<?xml version=\"1.0\"?><?xml-stylesheet href=\"{web}/c.css\"?><!DOCTYPE svg SYSTEM \"{web}/a.dtd\">"
                + Drawing(inside + "<rect x='8' width='1' height='1' fill='#00f'/>");
            using Bitmap icon = PickedIcon.Load(Svg(text), 0, 90);

            Assert.False(server.Pending());
            // The rest of the drawing is still there, and the other file is not in it.
            Is(Color.Blue, icon.GetPixel(85, 5));
            Is(Color.Transparent, icon.GetPixel(45, 45));
        }
        finally { server.Stop(); }
    }

    [Fact]
    public void ABadSvgIsTurnedDown()
    {
        Assert.Null(PickedIcon.Load(Svg("not a drawing")));
        Assert.Null(PickedIcon.Load(Svg("")));
        Assert.Null(PickedIcon.Load(Path.Combine(_root, "gone.svg")));

        // Names made of names, which would grow to gigabytes.
        var bomb = new StringBuilder("<!DOCTYPE svg [<!ENTITY a0 \"aaaaaaaaaa\">");
        for (int i = 1; i < 12; i++) bomb.Append($"<!ENTITY a{i} \"").Insert(bomb.Length, $"&a{i - 1};", 10).Append("\">");
        Assert.Null(PickedIcon.Load(Svg(bomb + "]><svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 9 9\"><text>&a11;</text></svg>")));
    }

    // Each of these took the whole process down, or never ended, before it was looked at first.
    [Theory]
    [InlineData("<g id='a'><use xlink:href='#b'/></g><g id='b'><use xlink:href='#a'/></g>")]
    [InlineData("<linearGradient id='g' xlink:href='#h'/><linearGradient id='h' xlink:href='#g'/><rect width='9' height='9' fill='url(#g)'/>")]
    [InlineData("<pattern id='p' width='1' height='1'><rect width='9' height='9' fill='url(#p)'/></pattern><rect width='9' height='9' fill='url(#p)'/>")]
    [InlineData("<pattern id='p' width='1' height='1'><rect width='9' height='9' style='fill: url( \"#p\" )'/></pattern><rect width='9' height='9' fill='url(#p)'/>")]
    [InlineData("<style>g .a, b{fill:url(#p)}</style><pattern id='p' width='1' height='1'><rect class='z a' width='9' height='9'/></pattern><rect class='a' width='9' height='9'/>")]
    [InlineData("<style>rect{fill:url(#p)}</style><pattern id='p' width='1' height='1'><rect width='9' height='9'/></pattern><rect width='9' height='9'/>")]
    public void ADrawingMadeOfItselfIsTurnedDown(string inside)
        => Assert.Null(PickedIcon.Load(Svg(Drawing(inside))));

    [Fact]
    public void ADrawingThatNeverEndsIsTurnedDown()
    {
        var many = new StringBuilder("<rect id='a0' width='1' height='1'/>");
        for (int i = 1; i < 10; i++)
            many.Append($"<g id='a{i}'>").Insert(many.Length, $"<use xlink:href='#a{i - 1}'/>", 10).Append("</g>");
        Assert.Null(PickedIcon.Load(Svg(Drawing(many.ToString()))));

        string deep = new StringBuilder().Insert(0, "<g>", 20000).Append("<rect width='9' height='9'/>").Insert(60000 + 28, "</g>", 20000).ToString();
        Assert.Null(PickedIcon.Load(Svg(Drawing(deep))));
    }

    [Fact] // The look at it beforehand must not turn down what drawing programs write.
    public void PartsUsedMoreThanOnceAreFine()
    {
        using Bitmap icon = PickedIcon.Load(Svg(Drawing("""
            <style>.a{fill:url(#two)} .b{fill:#fff}</style>
            <defs><linearGradient id="one"><stop offset="0" stop-color="#070"/><stop offset="1" stop-color="#070"/></linearGradient>
            <linearGradient id="two" xlink:href="#one"/><g id="dot"><rect class="a" width="3" height="9"/></g></defs>
            <use xlink:href="#dot"/><use xlink:href="#dot" x="6"/><a xlink:href="#Layer"><rect class="b" x="3" width="3" height="9"/></a>
            """)), 0, 90);
        Is(Color.FromArgb(0, 0x77, 0), icon.GetPixel(15, 45));
        Is(Color.White, icon.GetPixel(45, 45));
        Is(Color.FromArgb(0, 0x77, 0), icon.GetPixel(75, 45));
    }

    [Fact]
    public void APictureInsideTheFileIsDrawn()
    {
        using var red = new Bitmap(4, 4);
        using (var g = Graphics.FromImage(red)) g.Clear(Color.Red);
        using Bitmap icon = PickedIcon.Load(Svg(Drawing($"<image width='9' height='9' xlink:href='data:image/png;base64,{PickedIcon.Encode(red)}'/>")), 0, 90);
        Is(Color.Red, icon.GetPixel(45, 45));
    }

    private static string Drawing(string inside)
        => $"<svg id='Layer' xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' viewBox='0 0 9 9'>{inside}</svg>";

    [Fact]
    public void ALibraryOfIconsGivesTheOneThatIsPicked()
    {
        string path = Path.Combine(_root, "icons.icl");
        File.WriteAllBytes(path, Library(Color.Red, Color.Lime, Color.Blue));

        Assert.True(PickedIcon.HoldsIcons(path));
        Assert.Equal(3, PickedIcon.CountIcons(path));
        Assert.Null(PickedIcon.Load(path, 3));
        using Bitmap second = PickedIcon.Load(path, 1, 256);
        Is(Color.Lime, second.GetPixel(second.Width / 2, second.Height / 2));
        using Bitmap third = PickedIcon.Load(path, 2);
        Is(Color.Blue, third.GetPixel(third.Width / 2, third.Height / 2));
    }

    [Fact]
    public void AProgramGivesItsIconAtTheLargestSizeItHas()
    {
        string program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.True(PickedIcon.CountIcons(program) > 1);
        using Bitmap icon = PickedIcon.Load(program, 0, 1280);
        Assert.Equal(new Size(256, 256), icon.Size);
    }

    // A library as .icl files are: the 16-bit kind, from before Windows 95, with one
    // 32-pixel icon of each colour.
    private static byte[] Library(params Color[] colors)
    {
        const int Shift = 4, Header = 0x40, Table = Header + 0x40;
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        int tableEnd = Table + 2 + (8 + 12 * colors.Length) * 2 + 2 + 2;
        int Aligned(int at) => (at + 15) & ~15;

        byte[][] pictures = Array.ConvertAll(colors, Picture);
        int pictureSize = Aligned(pictures[0].Length), first = Aligned(tableEnd), groups = first + pictureSize * colors.Length;

        w.Write((byte)'M'); w.Write((byte)'Z');
        file.Position = 0x3C; w.Write(Header);
        file.Position = Header; w.Write((byte)'N'); w.Write((byte)'E');
        file.Position = Header + 0x0C; w.Write((ushort)0x8000);     // a library
        file.Position = Header + 0x22; w.Write((ushort)0x40);       // segments: none
        w.Write((ushort)(Table - Header));                          // resources
        w.Write((ushort)(tableEnd - 2 - Header));                   // names: none
        file.Position = Header + 0x32; w.Write((ushort)Shift);
        file.Position = Header + 0x36; w.Write((byte)2);            // for Windows
        file.Position = Header + 0x3E; w.Write((ushort)0x0300);     // 3.0 or later

        file.Position = Table;
        w.Write((ushort)Shift);
        void Kind(int type, int at, int each, int length)
        {
            w.Write((ushort)(0x8000 | type)); w.Write((ushort)colors.Length); w.Write(0);
            for (int i = 0; i < colors.Length; i++)
            {
                w.Write((ushort)((at + i * each) >> Shift)); w.Write((ushort)(Aligned(length) >> Shift));
                w.Write((ushort)0x1C30); w.Write((ushort)(0x8000 | (i + 1))); w.Write(0);
            }
        }
        Kind(3, first, pictureSize, pictures[0].Length);
        Kind(14, groups, 32, 20);
        w.Write((ushort)0);

        for (int i = 0; i < colors.Length; i++)
        {
            file.Position = first + i * pictureSize;
            w.Write(pictures[i]);
            file.Position = groups + i * 32;
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1);
            w.Write((byte)32); w.Write((byte)32); w.Write((ushort)0);
            w.Write((ushort)1); w.Write((ushort)32); w.Write(pictures[i].Length); w.Write((ushort)(i + 1));
        }
        file.SetLength(Aligned((int)file.Length) + 16);
        return file.ToArray();
    }

    private static byte[] Picture(Color color)
    {
        using var data = new MemoryStream();
        using var w = new BinaryWriter(data);
        w.Write(40); w.Write(32); w.Write(64); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(0); w.Write(32 * 32 * 4); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int i = 0; i < 32 * 32; i++) w.Write(color.ToArgb());
        w.Write(new byte[32 * 4]);
        return data.ToArray();
    }
}
