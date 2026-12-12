using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// How long the last clicks on a group took to show its panel, split into the
    /// part Windows spends starting our process and the part we spend after that.
    ///
    /// Issue #17: a group opened in about three seconds after a few minutes without
    /// use, on a PC we can't see. Which half those seconds are in decides the fix,
    /// so each click leaves one line here, and the user can paste the file in the
    /// issue. It holds the time of day and durations only, in the temp folder, and keeps
    /// the last <see cref="Keep"/> lines.
    /// </summary>
    public static class OpenTimes
    {
        private const int Keep = 40;

        public static string FilePath
            => Path.Combine(Path.GetTempPath(), "TaskbarGroupsFluent-open-times.txt");

        /// <summary>
        /// When Windows created this process, in universal time. Asked for directly:
        /// the launcher runs on every click, and .NET's own Process class would be
        /// most of what it loads.
        /// </summary>
        public static DateTime ProcessStart()
            => GetProcessTimes(new IntPtr(-1), out long created, out _, out _, out _)
                ? DateTime.FromFileTimeUtc(created) : DateTime.UtcNow;

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

        /// <summary>
        /// Notes one click: how it was served ("warm" by the panel kept loaded, or
        /// "cold" by starting one), how long Windows took to start this process
        /// (<paramref name="startMs"/>) and how long it took in all. A cold one
        /// also says why no loaded panel took it (<paramref name="detail"/>), which
        /// the times alone could not tell in issue #20.
        /// </summary>
        public static void Note(string how, double startMs, double totalMs, string detail = null)
        {
            try
            {
                string line = string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss} {1} start={2:0}ms total={3:0}ms",
                    DateTime.Now, how, startMs, totalMs);
                if (!string.IsNullOrEmpty(detail)) line += " " + detail;
                string path = FilePath;
                var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new System.Collections.Generic.List<string>();
                lines.Add(line);
                if (lines.Count > Keep) lines.RemoveRange(0, lines.Count - Keep);
                File.WriteAllLines(path, lines);
            }
            catch { /* a time we could not note changes nothing for the user */ }
        }
    }
}
