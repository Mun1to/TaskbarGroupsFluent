#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// How a program of a group is started: as a double-click on it in File Explorer
    /// starts it, in its own folder.
    ///
    /// Issue #38: a program started from a group got the panel's folder as its working
    /// folder, since that is what Windows gives it when nobody says. One that looks for
    /// its own files from there, as the Coherent GT Debugger does, found none and closed
    /// without a word, while the same program opened fine from File Explorer.
    /// </summary>
    public static class ProgramStart
    {
        /// <summary>
        /// The folder <paramref name="path"/> is in, or "" for what is not a file on
        /// disk, such as a web address. It is worked out from the text alone: asking the
        /// disk would hold the panel up for as long as a sleeping drive takes to answer.
        /// </summary>
        public static string FolderOf(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try { return Path.IsPathFullyQualified(path) ? Path.GetDirectoryName(path) ?? string.Empty : string.Empty; }
            catch { return string.Empty; }
        }

        /// <summary>
        /// The folder the user wrote for a program to start in, ready to use: without the
        /// quotes it may have been copied with, and with its variables, as %USERPROFILE%,
        /// in place. "" for none, or for one that is no whole path.
        /// </summary>
        public static string FolderAsked(string? startIn)
        {
            if (string.IsNullOrWhiteSpace(startIn)) return string.Empty;
            try
            {
                string folder = Environment.ExpandEnvironmentVariables(startIn.Trim().Trim('"').Trim());
                return Path.IsPathFullyQualified(folder) ? folder : string.Empty;
            }
            catch { return string.Empty; }
        }

        /// <summary>
        /// A program, or a shortcut to one: Windows adds the arguments after the
        /// shortcut's own, and a shortcut that says where to start keeps its say. Unless
        /// the user gave the entry a folder: that one decides, and as Windows would still
        /// go by the shortcut, what it opens is started in its place. A folder that is not
        /// there counts as none: Windows would start the program at the root of the disk.
        /// </summary>
        public static ProcessStartInfo For(string path, ProgramShortcut entry)
        {
            string folder = FolderAsked(entry.StartIn), arguments = entry.Arguments ?? string.Empty;
            if (!IsThere(folder)) folder = string.Empty;
            if (folder.Length > 0 && Opens(path) is var (target, own))
            {
                path = target;
                arguments = (own + " " + arguments).Trim();
            }

            var start = new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = folder.Length > 0 ? folder : FolderOf(path),
                WindowStyle = entry.OpensAs switch
                {
                    WindowSize.Minimized => ProcessWindowStyle.Minimized,
                    WindowSize.Maximized => ProcessWindowStyle.Maximized,
                    _ => ProcessWindowStyle.Normal
                }
            };
            if (!string.IsNullOrWhiteSpace(arguments)) start.Arguments = arguments;
            // "runas" is what asks Windows for the elevated start; declining the
            // prompt throws, which the caller takes as a start that failed.
            if (entry.RunAsAdmin) start.Verb = "runas";
            return start;
        }

        // A share that is off takes some twenty seconds to say so, with the panel waiting for it.
        private static bool IsThere(string folder)
        {
            if (folder.Length == 0) return false;
            string root = Path.GetPathRoot(folder) ?? string.Empty;
            bool share = root is ['\\' or '/', '\\' or '/', ..] || new DriveInfo(root).DriveType == DriveType.Network;
            if (!share) return Directory.Exists(folder);
            var asked = Task.Run(() => Directory.Exists(folder));
            return asked.Wait(2000) && asked.Result;
        }

        // What a shortcut opens and with what, or null for what is not one or does not say.
        private static (string Target, string Arguments)? Opens(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                if (!ShellLink.TryReadTarget(path, out string target, out string arguments)) return null;
                target = Environment.ExpandEnvironmentVariables(target ?? string.Empty);
                return Path.IsPathFullyQualified(target) ? (target, arguments ?? string.Empty) : null;
            }
            catch { return null; }
        }
    }
}
