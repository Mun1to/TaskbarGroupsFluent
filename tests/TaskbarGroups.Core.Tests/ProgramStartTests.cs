using System;
using System.Diagnostics;
using System.IO;
using System.Xml.Serialization;
using TaskbarGroups.Core;
using Xunit;

// Issue #38: a program started from a group got the panel's folder as its working
// folder, and one that looks for its own files from there closed without a word.
public class ProgramStartTests
{
    [Theory]
    [InlineData(@"C:\MSFS SDK\Tools\CoherentGT Debugger\Debugger.exe", @"C:\MSFS SDK\Tools\CoherentGT Debugger")]
    [InlineData(@"C:\Users\someone\Desktop\Debugger.lnk", @"C:\Users\someone\Desktop")]
    [InlineData(@"\\server\tools\app\app.exe", @"\\server\tools\app")]
    [InlineData(@"D:\start.bat", @"D:\")]
    public void AProgramStartsInItsOwnFolder(string path, string folder)
        => Assert.Equal(folder, ProgramStart.For(path, new ProgramShortcut { FilePath = path }).WorkingDirectory);

    [Theory] // None of these has a folder to start in, and a made-up one stops Windows from opening it.
    [InlineData("steam://rungameid/10")]
    [InlineData("https://example.com/a/b")]
    [InlineData("shell:AppsFolder\\Some.App_123!App")]
    [InlineData("notepad.exe")]
    [InlineData(@"D:\")]
    [InlineData("")]
    [InlineData(null)]
    public void WhatIsNotAFileIsGivenNoFolder(string path)
        => Assert.Equal("", ProgramStart.FolderOf(path));

    [Fact]
    public void ArgumentsAndAnElevatedStartAreKept()
    {
        var start = ProgramStart.For(@"C:\a\b.exe", new ProgramShortcut { Arguments = "--x 1", RunAsAdmin = true });
        Assert.Equal("--x 1", start.Arguments);
        Assert.Equal("runas", start.Verb);
        Assert.True(start.UseShellExecute);
        Assert.Equal(ProcessWindowStyle.Normal, start.WindowStyle);
    }

    [Fact]
    public void TheFolderAndTheWindowTheUserAskedForAreKept()
    {
        var start = ProgramStart.For(@"C:\a\b.exe", new ProgramShortcut { StartIn = $" \"{Path.GetTempPath()}\" ", OpensAs = WindowSize.Maximized });
        Assert.Equal(Path.GetTempPath(), start.WorkingDirectory);
        Assert.Equal(ProcessWindowStyle.Maximized, start.WindowStyle);
        Assert.Equal(ProcessWindowStyle.Minimized, ProgramStart.For(@"C:\a\b.exe", new ProgramShortcut { OpensAs = WindowSize.Minimized }).WindowStyle);
    }

    [Theory]
    [InlineData(@"%SystemRoot%\System32", true)]
    [InlineData("Work", false)]      // from where? nobody knows
    [InlineData("  ", false)]
    [InlineData(null, false)]
    public void AFolderToStartInIsAWholePath(string startIn, bool goes)
        => Assert.Equal(goes ? Environment.SystemDirectory : "", ProgramStart.FolderAsked(startIn), ignoreCase: true);

    [Fact] // Windows goes by the folder a shortcut has of its own, whatever it is told.
    public void WithAFolderOfItsOwnWhatTheShortcutOpensIsStartedInstead()
    {
        string root = Directory.CreateTempSubdirectory("tbg-start-").FullName;
        try
        {
            string program = Path.Combine(root, "Notes.exe"), link = Path.Combine(root, "Notes.lnk");
            File.WriteAllText(program, "");
            ShellLink.InstallShortcut(program, "", "Notes", root, program, link, "--quiet");

            var asItIs = ProgramStart.For(link, new ProgramShortcut { Arguments = "a.txt", OpensAs = WindowSize.Maximized });
            Assert.Equal((link, "a.txt"), (asItIs.FileName, asItIs.Arguments));
            var elsewhere = ProgramStart.For(link, new ProgramShortcut { Arguments = "a.txt", StartIn = Path.GetTempPath() });
            Assert.Equal((program, "--quiet a.txt", Path.GetTempPath()), (elsewhere.FileName, elsewhere.Arguments, elsewhere.WorkingDirectory));

            // One that is not there is as if nothing had been asked.
            var gone = ProgramStart.For(link, new ProgramShortcut { StartIn = Path.Combine(root, "gone") });
            Assert.Equal((link, ""), (gone.FileName, gone.Arguments));
            Assert.Equal(root, ProgramStart.For(program, new ProgramShortcut { StartIn = Path.Combine(root, "gone") }).WorkingDirectory);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact] // A group saved by this version reads the same in one from before, and the other way round.
    public void AnEntryWithoutTheseOptionsIsSavedAsItAlwaysWas()
    {
        static string Saved(ProgramShortcut entry)
        {
            using var text = new StringWriter();
            new XmlSerializer(typeof(ProgramShortcut)).Serialize(text, entry);
            return text.ToString();
        }
        string plain = Saved(new ProgramShortcut { FilePath = @"C:\a\b.exe" });
        Assert.DoesNotContain("StartIn", plain);
        Assert.DoesNotContain("OpensAs", plain);
        Assert.DoesNotContain("HasStartOptions", plain);

        using var saved = new StringReader(Saved(new ProgramShortcut { FilePath = @"C:\a\b.exe", StartIn = @"D:\Work", OpensAs = WindowSize.Minimized }));
        var back = (ProgramShortcut)new XmlSerializer(typeof(ProgramShortcut)).Deserialize(saved);
        Assert.Equal((@"D:\Work", WindowSize.Minimized, true), (back.StartIn, back.OpensAs, back.HasStartOptions));
    }
}
