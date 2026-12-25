#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// What the app's own menu for a program of a group needs to know about it: what to
    /// start for "Run as administrator" and what to show for "Open file location".
    /// </summary>
    public static class ProgramPlace
    {
        /// <summary>
        /// Both answers, found away from the caller's thread and without waiting for a
        /// drive that is asleep or a server that is gone: what is not known in time is null.
        /// </summary>
        public static (string? Elevate, string? Show) Of(ProgramShortcut entry, int waitMs = 400)
        {
            string? elevate = null, show = null;
            var ask = new Thread(() =>
            {
                Volatile.Write(ref elevate, ToElevate(entry));
                Volatile.Write(ref show, ToShow(entry));
            }) { IsBackground = true, Name = "program-place" };
            ask.SetApartmentState(ApartmentState.STA);
            ask.Start();
            ask.Join(waitMs);
            return (Volatile.Read(ref elevate), Volatile.Read(ref show));
        }

        /// <summary>
        /// What to start to run <paramref name="entry"/> as administrator, or null when
        /// that makes no sense for it: a document, a folder, a web address, a Store app,
        /// or a program the group already starts that way.
        /// </summary>
        public static string? ToElevate(ProgramShortcut entry)
        {
            if (entry.RunAsAdmin) return null;
            try
            {
                string? path = PathOf(entry);
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
                return IsProgram(TargetOf(path)) ? path : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// The file or folder to show in File Explorer: for a shortcut, what it opens, as
        /// Windows does. Null for what is nowhere on disk.
        /// </summary>
        public static string? ToShow(ProgramShortcut entry)
        {
            try
            {
                string? path = PathOf(entry);
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
                string target = TargetOf(path);
                return Exists(target) ? target : Exists(path) ? path : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// Opens the folder <paramref name="path"/> is in, with it selected. By the shell's
        /// own call and not a command line, so no space or comma in the path can break it.
        /// </summary>
        public static bool Show(string path)
        {
            IntPtr item = IntPtr.Zero;
            try
            {
                return SHParseDisplayName(path, IntPtr.Zero, out item, 0, out _) == 0
                    && SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0;
            }
            catch { return false; }
            finally { Marshal.FreeCoTaskMem(item); }
        }

        private static string? PathOf(ProgramShortcut entry)
        {
            if (entry.IsGroup || entry.IsSeparator) return null;
            string? app = entry.isWindowsApp ? entry.FilePath : ShellFolder.AppIdOf(entry.ShellItem);
            string? path = app is not null ? AppCatalog.DesktopLaunchPath(app)
                : entry.IsShellItem ? ShellFolder.PathOf(entry.ShellItem)
                : Environment.ExpandEnvironmentVariables(entry.FilePath ?? string.Empty);
            // What was deleted is still on disk, inside the Recycle Bin and under another
            // name: nothing to run, and nowhere to take anyone.
            return path is null || path.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) ? null : path;
        }

        private static string TargetOf(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            return ShellLink.TryReadTarget(path, out string target, out _) && !string.IsNullOrWhiteSpace(target)
                ? Environment.ExpandEnvironmentVariables(target) : path;
        }

        private static bool IsProgram(string path)
            => Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".bat" or ".cmd" or ".com" or ".msc";

        private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint asked, out uint got);
        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
    }
}
