using System;
using System.IO;
using System.Xml.Serialization;
using TaskbarGroups.Core;
using Xunit;

// Issue #36: a size for the apps' names in a group's panel.
public class PanelTextSizeTests
{
    private static Category Read(string xml)
    {
        using var reader = new StringReader(xml);
        return (Category)new XmlSerializer(typeof(Category)).Deserialize(reader)!;
    }

    [Fact]
    public void AGroupSavedBeforeKeepsTheNormalSize()
        => Assert.Equal(PanelLayouts.NormalTextScale,
            Read("<?xml version=\"1.0\"?><Category><Name>g</Name></Category>").TextScale);

    [Fact]
    public void ABiggerSizeSurvivesSavingAndOpeningTheGroup()
    {
        string dir = Path.Combine(Path.GetTempPath(), "tgf-textscale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "ObjectData.xml"),
                "<?xml version=\"1.0\"?><Category><Name>g</Name><TextScale>140</TextScale></Category>");
            Assert.Equal(140, new Category(dir).TextScale);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(120, 1.2)]
    [InlineData(140, 1.4)]
    [InlineData(77, 1.0)]
    public void OnlyTheOfferedSizesScaleTheNames(int stored, double scale)
        => Assert.Equal(scale, PanelLayouts.TextScale(stored), 3);

    [Fact]
    public void AFolderInsideAGroupWritesLikeIt()
        => Assert.Equal(140, Category.ForFolder("f", "C:\\", new Category { TextScale = 140 }).TextScale);
}
