#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TaskbarGroups.Core
{
    /// <summary>The letters a group's icon can be made of.</summary>
    public static class GroupLetters
    {
        /// <summary>More than this nobody reads at the size of the taskbar.</summary>
        public const int Longest = 3;

        /// <summary>What of a text goes in the icon.</summary>
        public static string Cut(string? text) => string.Concat(Letters((text ?? "").Trim()).Take(Longest)).TrimEnd();

        /// <summary>
        /// Two letters for a group: the first of its first two words, past the little ones
        /// such as "and" or "de", or the first two of its only word.
        /// </summary>
        public static string For(string? name)
        {
            var words = (name ?? "").Split([' ', '-', '_', '.', ',', '&', '+', '/', '(', ')', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(Letters).Where(w => w.Count > 0).ToList();
            if (words.Count == 0) return "";

            // "y", "и" and "of" are left out, unless nothing else is left.
            var longer = words.Where(w => w.Count > 2 || char.IsUpper(w[0], 0) || char.IsDigit(w[0], 0)).ToList();
            if (longer.Count > 0) words = longer;
            return words.Count > 1
                ? (words[0][0] + words[1][0]).ToUpper(CultureInfo.CurrentCulture)
                : words[0][0].ToUpper(CultureInfo.CurrentCulture) + string.Concat(words[0].Skip(1).Take(1));
        }

        // As they are seen: an emoji or a letter with its accent is one, however it is written.
        private static List<string> Letters(string word)
        {
            var letters = new List<string>();
            for (var each = StringInfo.GetTextElementEnumerator(word); each.MoveNext();) letters.Add(each.GetTextElement());
            return letters;
        }
    }
}
