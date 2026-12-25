using System;
using System.IO;
using TaskbarGroups.Core;
using Xunit;

[Collection("Paths")]
public class TaskbarPinRenameTests
{
    [Fact]
    public void AnOldPinStillNeedsRepinningAfterItsLaunchArgumentHasBeenUpdated()
    {
        string root = Directory.CreateTempSubdirectory("tbg-rename-").FullName;
        string pins = Directory.CreateDirectory(Path.Combine(root, "pins")).FullName;
        string oldPins = Environment.GetEnvironmentVariable("TBGF_PINNED_DIR");
        try
        {
            Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", pins);
            string target = Path.Combine(root, "TaskbarGroups.Background.exe");
            File.WriteAllText(target, "");
            string pinned = Path.Combine(pins, "Game.lnk");
            string fresh = Path.Combine(root, "Fun.lnk");
            ShellLink.InstallShortcut(target, Category.AppIdPrefix + "Game", "Game", root, target, pinned, "Game");
            ShellLink.InstallShortcut(target, Category.AppIdPrefix + "Fun", "Fun", root, target, fresh, "Fun");

            Assert.Equal(pinned, TaskbarPin.FindPinnedShortcut("Game", target));
            File.Copy(fresh, pinned, true); // What previous versions did when saving a rename.
            Assert.Equal(pinned, TaskbarPin.FindPinnedShortcut("Fun", target));
            Assert.True(TaskbarPin.NeedsRepin(pinned, fresh));

            File.Delete(pinned);
            File.Copy(fresh, Path.Combine(pins, "Fun.lnk"));
            string replacement = TaskbarPin.FindPinnedShortcut("Fun", target);
            Assert.NotNull(replacement);
            Assert.False(TaskbarPin.NeedsRepin(replacement, fresh));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", oldPins);
            Directory.Delete(root, true);
        }
    }

    // Issue #43: with an app called the same on the taskbar, Windows calls the group
    // "Harness (2)" however many times it is pinned again.
    [Theory]
    [InlineData("Harness (2).lnk", true, false)]
    [InlineData("Harness (12).lnk", true, false)]
    [InlineData("Harness (2).lnk", false, true)]     // the other one is gone: now it would help
    [InlineData("Harness.lnk", false, false)]
    [InlineData("harness.lnk", false, true)]
    [InlineData("Harness (old).lnk", true, true)]
    [InlineData("Tools.lnk", true, true)]
    public void PinningAgainIsOnlyAskedForWhenItWouldChangeTheName(string pinned, bool nameTaken, bool asked)
    {
        string pins = Directory.CreateTempSubdirectory("tbg-repin-").FullName;
        try
        {
            if (nameTaken) File.WriteAllText(Path.Combine(pins, "Harness.lnk"), "");
            Assert.Equal(asked, TaskbarPin.NeedsRepin(Path.Combine(pins, pinned), @"C:\groups\Harness.lnk"));
        }
        finally { Directory.Delete(pins, true); }
    }

    // Issue #43 again: the editor says it before the group is pinned, when something
    // on the taskbar already goes by the name the group is given.
    [Fact]
    public void ANameIsTakenByAnythingPinnedThatIsNotAGroup()
    {
        string root = Directory.CreateTempSubdirectory("tbg-taken-").FullName;
        string pins = Directory.CreateDirectory(Path.Combine(root, "pins")).FullName;
        string oldPins = Environment.GetEnvironmentVariable("TBGF_PINNED_DIR");
        try
        {
            Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", pins);
            string program = Path.Combine(root, "Harness.exe"), panel = Path.Combine(root, "TaskbarGroups.Background.exe");
            File.WriteAllText(program, "");
            File.WriteAllText(panel, "");
            ShellLink.InstallShortcut(program, "", "Harness", root, program, Path.Combine(pins, "Harness.lnk"), "");
            ShellLink.InstallShortcut(panel, Category.AppIdPrefix + "Games", "Games", root, panel, Path.Combine(pins, "Games.lnk"), "Games");

            Assert.True(TaskbarPin.IsNameTaken("Harness"));
            Assert.True(TaskbarPin.IsNameTaken(" harness "));
            Assert.False(TaskbarPin.IsNameTaken("Games"));   // a group: its own button, or one of the same name
            Assert.False(TaskbarPin.IsNameTaken("Fun"));
            Assert.False(TaskbarPin.IsNameTaken(""));
            Assert.False(TaskbarPin.IsNameTaken("a:b|c?"));

            File.WriteAllText(Path.Combine(pins, "Broken.lnk"), "");
            Assert.True(TaskbarPin.IsNameTaken("Broken"));   // Windows goes by the file, whatever is in it
        }
        finally
        {
            Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", oldPins);
            Directory.Delete(root, true);
        }
    }
}
