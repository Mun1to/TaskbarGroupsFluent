using System.Runtime.InteropServices;
using TaskbarGroups.Core;

namespace TaskbarGroups.Launcher;

/// <summary>
/// What a pinned group starts. A click goes to the panel that is already loaded, and
/// everything else, along with a click nobody took, to the panel's own program.
///
/// That program did this too, and still can, but Windows had to load .NET first, some
/// forty files of it, for the few milliseconds this takes. Once those files had gone cold,
/// after a while without a click, loading them again took about a second (issue #37).
/// This loads none of them.
/// </summary>
internal static class Program
{
    private static void Main(string[] args)
    {
        // Real pixels everywhere: told otherwise, Windows scales them for a program
        // that does not say it can tell, and where the panel waits is a coordinate.
        SetProcessDpiAwarenessContext(PerMonitorV2);

        // A separator on the taskbar: there is nothing to open. Category's
        // SeparatorArgument, which is not within reach here.
        if (Array.Exists(args, a => a.Equals("--taskbar-separator", StringComparison.OrdinalIgnoreCase))) return;

        var click = PanelClick.Read(args);
        if (click is not null)
        {
            // The second click on a group's button closes its panel instead of opening
            // it again: pressing the button already closed it (issue #17).
            if (ClickToggle.JustClosed(click.Group)) return;

            if (click.HandOff())
            {
                OpenTimes.Note("warm", click.StartMs, click.Age);
                return;
            }
            Environment.SetEnvironmentVariable(PanelClick.RelayVariable, click.ToRelay());
        }
        StartPanel();
    }

    private static void StartPanel()
    {
        string panel = Path.Combine(AppContext.BaseDirectory, "TaskbarGroups.Panel.exe");
        string line = CommandLine.For(panel, Marshal.PtrToStringUni(GetCommandLine()));

        var startup = new STARTUPINFO { Size = Marshal.SizeOf<STARTUPINFO>() };
        if (!CreateProcess(panel, (line + '\0').ToCharArray(), 0, 0, false, 0, 0, null, ref startup, out PROCESS_INFORMATION started))
            return;

        // The click was the user's, so Windows lets this process take the foreground;
        // the panel is the one that needs to.
        AllowSetForegroundWindow(started.ProcessId);
        CloseHandle(started.Thread);
        CloseHandle(started.Process);
    }

    private static readonly nint PerMonitorV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedData, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcess(string program, [In, Out] char[] line, nint processAttributes, nint threadAttributes,
        bool inheritHandles, int flags, nint environment, string folder, ref STARTUPINFO startup, out PROCESS_INFORMATION info);

    [DllImport("kernel32.dll", EntryPoint = "GetCommandLineW", ExactSpelling = true)]
    private static extern nint GetCommandLine();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint context);
}
