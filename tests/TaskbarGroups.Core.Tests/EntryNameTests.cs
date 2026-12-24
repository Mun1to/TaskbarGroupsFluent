using System.IO;
using TaskbarGroups.Core;
using Xunit;

// Issue #42: a folder whose name starts with a dot was left without a name.
public class EntryNameTests
{
    [Theory]
    [InlineData(@"C:\Users\me\.dsh", true, ".dsh")]
    [InlineData(@"C:\Users\me\.dsh", false, ".dsh")]          // saved before, by a version that could not tell
    [InlineData(@"C:\Users\me\.dsh\", true, ".dsh")]
    [InlineData(@"C:\tools\v1.2", true, "v1.2")]
    [InlineData(@"C:\tools\node.js", true, "node.js")]
    [InlineData(@"C:\tools\notepad.exe", false, "notepad")]
    [InlineData(@"C:\tools\.gitconfig", false, ".gitconfig")]
    [InlineData(@"C:\tools\.eslintrc.json", false, ".eslintrc")]
    [InlineData(@"D:\", true, @"D:\")]
    [InlineData("", false, "")]
    [InlineData(null, false, "")]
    public void NeverEmpty(string path, bool folder, string name)
        => Assert.Equal(name, ProgramShortcut.NameFor(path, folder));

    [Fact]
    public void AFolderAddedToAGroupHasItsWholeName()
    {
        string root = Directory.CreateTempSubdirectory("tbg-names-").FullName;
        try
        {
            string dot = Directory.CreateDirectory(Path.Combine(root, ".dsh")).FullName;
            Assert.Equal(".dsh", ProgramShortcut.ForPath(dot).name);
            string dotted = Directory.CreateDirectory(Path.Combine(root, "v1.2")).FullName;
            Assert.Equal("v1.2", ProgramShortcut.ForPath(dotted).name);
        }
        finally { Directory.Delete(root, true); }
    }
}
