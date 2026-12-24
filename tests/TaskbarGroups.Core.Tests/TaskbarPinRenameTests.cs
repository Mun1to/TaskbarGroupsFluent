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
}
