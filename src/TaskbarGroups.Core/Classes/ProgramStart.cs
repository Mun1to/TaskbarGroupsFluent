#nullable enable

using System;
using System.Diagnostics;
using System.IO;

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
        /// A program, or a shortcut to one: Windows adds the arguments after the
        /// shortcut's own, and a shortcut that says where to start keeps its say.
        /// </summary>
        public static ProcessStartInfo For(string path, ProgramShortcut entry)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = FolderOf(path) };
            if (!string.IsNullOrWhiteSpace(entry.Arguments)) start.Arguments = entry.Arguments;
            // "runas" is what asks Windows for the elevated start; declining the
            // prompt throws, which the caller takes as a start that failed.
            if (entry.RunAsAdmin) start.Verb = "runas";
            return start;
        }
    }
}
