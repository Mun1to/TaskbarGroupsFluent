#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// What came of starting each program of a group, for when one does not open on a PC
    /// we can't see.
    ///
    /// Issue #38 was a program that Windows did start and that closed on its own a moment
    /// later. From the panel that looks the same as Windows turning it down, and nothing
    /// was kept of either. Now each start leaves a line, and so does a program that ends
    /// within <see cref="Watched"/>, with the code it ended with. One that hands its work
    /// to a copy already running ends at once too, and that is no failure, so the line only
    /// says what happened.
    ///
    /// The file sits in the temp folder next to the others and keeps the last
    /// <see cref="Keep"/> lines. It holds the programs' paths, with the user's own folder
    /// as %USERPROFILE%, and not their arguments, which can hold anything.
    /// </summary>
    public sealed class LaunchTrace
    {
        public const int Keep = 100;

        /// <summary>How long a program is looked at after it starts.</summary>
        public static readonly TimeSpan Watched = TimeSpan.FromSeconds(10);

        public static string FilePath
            => Path.Combine(Path.GetTempPath(), "TaskbarGroupsFluent-launches.txt");

        private readonly Action<string> _write;

        public LaunchTrace() : this(line => HoverTrace.Append(FilePath, line, Keep)) { }

        public LaunchTrace(Action<string> write) => _write = write;

        /// <summary>
        /// Starts a program and notes how it went. Whatever Windows says against it is
        /// thrown on to the caller, once written down.
        /// </summary>
        public void Start(ProcessStartInfo start)
        {
            string what = start.FileName;
            Process? program;
            try { program = Process.Start(start); }
            catch (Exception e)
            {
                Write($"{what}: not started, {e.Message}");
                throw;
            }

            Write($"{what}: started in {(start.WorkingDirectory.Length > 0 ? start.WorkingDirectory : "no folder of its own")}"
                + (string.IsNullOrEmpty(start.Arguments) ? "" : ", with arguments")
                + (start.Verb == "runas" ? ", as administrator" : ""));
            // Null when a program that was already running took it.
            if (program is not null) _ = Follow(what, program);
        }

        /// <summary>For what is opened through Windows itself, which does not say how it went.</summary>
        public void Opened(string what, bool ok = true) => Write($"{what}: {(ok ? "opened through Windows" : "Windows could not open it")}");

        /// <summary>For what was not started because it was open, and whose window came to the front instead.</summary>
        public void Shown(string what) => Write($"{what}: already open, brought to the front");

        private async Task Follow(string what, Process program)
        {
            using (program)
            {
                var clock = Stopwatch.StartNew();
                try
                {
                    using var enough = new CancellationTokenSource(Watched);
                    await program.WaitForExitAsync(enough.Token).ConfigureAwait(false);
                    Write(string.Format(CultureInfo.InvariantCulture, "{0}: closed by itself after {1:0.0} s, code {2}",
                        what, clock.Elapsed.TotalSeconds, program.ExitCode));
                }
                catch (OperationCanceledException) { /* still open: all is well */ }
                catch { /* one started as administrator may not let itself be looked at */ }
            }
        }

        private void Write(string text)
        {
            try { _write(string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss} {1}", DateTime.Now, WithoutHome(text))); }
            catch { /* a line we could not write must not stop a program from opening */ }
        }

        // On the whole line: what Windows says of a failure names the program again.
        private static string WithoutHome(string text)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return home.Length > 0 ? text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : text;
        }
    }
}
