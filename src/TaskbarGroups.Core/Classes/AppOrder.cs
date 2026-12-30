#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// The apps of a group from A to Z. A separator stays where it is and splits them into
    /// sections, so each section is sorted on its own: an app never changes section.
    /// </summary>
    public static class AppOrder
    {
        /// <param name="name">What an entry is called where the user sees it; null for a separator.</param>
        public static List<T> ByName<T>(IEnumerable<T> entries, Func<T, string?> name)
        {
            // As the user's own language sorts, and "App 2" before "App 10".
            var order = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
            var sorted = new List<T>();
            var section = new List<(T Entry, string Name)>();
            void Close()
            {
                // Two of the same name keep the order they had.
                sorted.AddRange(section.OrderBy(e => e.Name, order).Select(e => e.Entry));
                section.Clear();
            }

            foreach (T entry in entries)
            {
                if (name(entry) is { } called) { section.Add((entry, called)); continue; }
                Close();
                sorted.Add(entry);
            }
            Close();
            return sorted;
        }
    }
}
