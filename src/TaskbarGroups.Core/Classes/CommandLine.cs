using System;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// The line the launcher starts the panel's program with: its own, with the other
    /// program in front. Passed on as it came, because taking it apart and putting it
    /// together again is where a name with a quote or a trailing backslash gets lost.
    /// </summary>
    public static class CommandLine
    {
        public static string For(string program, string ownLine)
            => "\"" + program + "\"" + Arguments(ownLine);

        /// <summary>
        /// What follows the program's name, with the space before it. Windows reads the
        /// name up to the next quote when it starts with one, and up to a space or a tab
        /// when it does not.
        /// </summary>
        public static string Arguments(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            int end = line[0] == '"'
                ? line.IndexOf('"', 1)
                : line.AsSpan().IndexOfAny(' ', '\t') - 1;
            if (end < 0) return string.Empty;

            string rest = line.Substring(end + 1).Trim(' ', '\t');
            return rest.Length == 0 ? string.Empty : " " + rest;
        }
    }
}
