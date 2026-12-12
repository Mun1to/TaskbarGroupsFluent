using System;
using System.IO;
using TaskbarGroups.Core;
using Xunit;

// Issue #37: the watcher keeps a panel loaded and has to start the panel's own program,
// not the launcher that now has its old name, or it would lose track of it at once.
public class PanelProgramTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tbgf-panel-").FullName;
    private string Launcher => Path.Combine(_dir, "TaskbarGroups.Background.exe");

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void WithTheLauncherInstalled_ThePanelIsTheOtherProgram()
    {
        string panel = Path.Combine(_dir, "TaskbarGroups.Panel.exe");
        File.WriteAllText(panel, "");
        Assert.Equal(panel, Paths.PanelProgramBeside(Launcher));
    }

    [Fact] // Built from the code without the launcher: one program does both.
    public void WithoutTheLauncher_ThereIsOnlyOneProgram()
        => Assert.Equal(Launcher, Paths.PanelProgramBeside(Launcher));
}
