using System;
using System.IO;
using Microsoft.Win32;
using TaskbarGroups.Core;
using Xunit;

[Collection("Paths")] // it moves the temp folder, which the others use
public class ClickToggleTests : IDisposable
{
    private const string Mark = ".toggletests";
    private readonly string _before = Environment.GetEnvironmentVariable("TBGF_CHANNEL");

    public ClickToggleTests() => Environment.SetEnvironmentVariable("TBGF_CHANNEL", Mark);

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKey(@"Software\TaskbarGroupsFluent.ClosedByClick" + Mark, throwOnMissingSubKey: false);
        Environment.SetEnvironmentVariable("TBGF_CHANNEL", _before);
    }

    // Issue #17: the click that closed the panel is swallowed, and only that one.
    [Fact]
    public void TheClickThatClosedAPanelDoesNotOpenItAgain()
    {
        ClickToggle.Remember("Work apps", 500, 1060);
        Assert.True(ClickToggle.JustClosed("Work apps", () => (505, 1058)));
        Assert.False(ClickToggle.JustClosed("Work apps", () => (505, 1058)));
    }

    [Fact]
    public void AClickOnAnotherGroupOpensThatOne()
    {
        ClickToggle.Remember("Work apps", 500, 1060);
        Assert.False(ClickToggle.JustClosed("Games", () => (505, 1058)));
    }

    [Fact]
    public void AClickSomewhereElseOpensItsPanel()
    {
        ClickToggle.Remember("Work apps", 500, 1060);
        Assert.False(ClickToggle.JustClosed("Work apps", () => (900, 1060)));
    }

    // Issue #37: this note was a file in the temp folder, and a click waited, with no
    // limit, for as long as that file took to open.
    [Fact]
    public void TheNoteIsNeverAFile()
    {
        string temp = Path.Combine(Path.GetTempPath(), "tbgf-toggle-" + Guid.NewGuid().ToString("N")[..8]);
        string tmp = Environment.GetEnvironmentVariable("TMP");
        Directory.CreateDirectory(temp);
        try
        {
            Environment.SetEnvironmentVariable("TMP", temp);
            Assert.StartsWith(temp, Path.GetTempPath());
            ClickToggle.Remember("Work apps", 500, 1060);
            Assert.Empty(Directory.GetFileSystemEntries(temp));
            Assert.True(ClickToggle.JustClosed("Work apps", () => (500, 1060)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", tmp);
            Directory.Delete(temp, recursive: true);
        }
    }
}
