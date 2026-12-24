using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using TaskbarGroups.Core;
using Xunit;

// A group's name is the name of its folder, and an exported group is a file that can
// come from anybody: neither may reach outside the folder of the groups.
[Collection("Paths")]
public class ImportedNameTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-import-").FullName;
    private readonly string _config = Paths.ConfigPath, _shortcuts = Paths.ShortcutsPath;

    public ImportedNameTests()
    {
        Paths.ConfigPath = Directory.CreateDirectory(Path.Combine(_home, "data", "config")).FullName;
        Paths.ShortcutsPath = Directory.CreateDirectory(Path.Combine(_home, "data", "Shortcuts")).FullName;
    }

    public void Dispose()
    {
        Paths.ConfigPath = _config;
        Paths.ShortcutsPath = _shortcuts;
        try { Directory.Delete(_home, true); } catch { }
    }

    private static void Write(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, "ObjectData.xml"));
        new System.Xml.Serialization.XmlSerializer(typeof(Category))
            .Serialize(file, new Category { Name = name, ShortcutList = new List<ProgramShortcut>() });
    }

    [Theory]
    [InlineData(@"..\..\outside")]
    [InlineData("../../outside")]
    [InlineData(@"<home>\outside")]   // a whole path, in here so that a failure writes nowhere else
    [InlineData("..")]
    [InlineData(". .")]
    [InlineData("*")]
    [InlineData("")]
    public void AnImportedGroupStaysAmongTheGroups(string name)
    {
        name = name.Replace("<home>", _home);
        string source = Path.Combine(_home, "from"), file = Path.Combine(_home, "shared" + GroupTransfer.Extension);
        Write(source, name);
        ZipFile.CreateFromDirectory(source, file);
        string[] Outside() => Directory.GetFileSystemEntries(_home, "*", SearchOption.AllDirectories)
            .Where(p => !p.StartsWith(Paths.ConfigPath + "\\") && !p.StartsWith(Paths.ShortcutsPath + "\\")).ToArray();
        string[] before = Outside();

        string imported = GroupTransfer.ImportFile(file);

        Assert.Equal(before, Outside());
        Assert.Equal(new[] { imported }, Directory.GetDirectories(Paths.ConfigPath).Select(Path.GetFileName));
        Assert.Equal(imported, new Category(Path.Combine(Paths.ConfigPath, imported)).Name);
        Assert.True(File.Exists(Paths.ShortcutFileFor(imported)));
    }

    [Fact]
    public void ItsFilesStayInTheFolderTheyAreUnpackedTo()
    {
        string file = Path.Combine(_home, "shared" + GroupTransfer.Extension);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        using (var text = new StreamWriter(zip.CreateEntry("../tbg-outside.txt").Open())) text.Write("x");

        Assert.ThrowsAny<IOException>(() => GroupTransfer.ImportFile(file));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "tbg-outside.txt")));
    }

    [Theory] // What deleting or editing the group would be done to.
    [InlineData("Tools", @"..\..\outside", "Tools")]
    [InlineData("Tools - copy", "Tools", "Tools - copy")]
    [InlineData("tools", "Tools", "Tools")]          // renamed changing only that: the folder keeps the old one
    public void AGroupIsCalledAsItsFolder(string folder, string written, string name)
    {
        Write(Path.Combine(Paths.ConfigPath, folder), written);
        Assert.Equal(name, new Category(Path.Combine(Paths.ConfigPath, folder)).Name);
        Assert.Equal(name, new Category(Path.Combine(Paths.ConfigPath, folder) + "\\").Name);
    }
}
