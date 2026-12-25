#nullable enable annotations

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TaskbarGroups.Core
{
    /// <summary>A group's shortcut as Windows actually stored it on the taskbar.</summary>
    public sealed class PinnedGroup
    {
        /// <summary>File name of the shortcut, without the .lnk extension.</summary>
        public string LinkName { get; init; } = string.Empty;

        /// <summary>The AppUserModelID saved inside the shortcut file.</summary>
        public string AppId { get; init; } = string.Empty;

        /// <summary>The group the shortcut launches, which is the name with a config folder.</summary>
        public string GroupName { get; init; } = string.Empty;
    }

    /// <summary>
    /// Reads the groups currently pinned to the taskbar, straight from the shortcuts
    /// Windows keeps for them.
    ///
    /// This is more roundabout than it looks, because nothing on a taskbar button
    /// carries the group's name. The AppUserModelID comes close, but it gets frozen
    /// twice over: the pin keeps the ID it was filed under, and the shortcut file
    /// keeps whatever it was last written with, so after a rename all three can
    /// disagree. Measured on a real taskbar, a group renamed from "Notas y
    /// Productividad" to "Notes and Productivity" showed the old ID on its button,
    /// the new ID inside its .lnk, and the new name in that .lnk's launch argument.
    ///
    /// The launch argument is the one that is always right, because it is exactly
    /// what the click path passes. So the job here is to find the shortcut a button
    /// belongs to, and <see cref="Resolve"/> tries the ways they can be tied together
    /// strongest first.
    /// </summary>
    public static class PinnedGroups
    {
        /// <summary>Where Windows keeps a shortcut for every taskbar pin.</summary>
        private static string PinFolder => Paths.TaskbarPinFolder;

        /// <summary>
        /// Every pinned group with a configuration still on disk. Pins can outlive the
        /// group they point at, and opening one of those would only flash a process
        /// that exits immediately.
        /// </summary>
        public static List<PinnedGroup> Scan()
        {
            var found = new List<PinnedGroup>();

            string[] links;
            try
            {
                string folder = PinFolder;
                if (!Directory.Exists(folder)) return found;
                links = Directory.GetFiles(folder, "*.lnk");
            }
            catch { return found; }

            foreach (string link in links)
            {
                if (!ShellLink.TryReadPinnedShortcut(link, requireArguments: true, out string target, out string arguments, out string appId))
                    continue;

                if (!IsOurFlyout(target)) continue;

                string group = (arguments ?? string.Empty).Trim().Trim('"');
                if (group.Length == 0 || !GroupExists(group)) continue;

                found.Add(new PinnedGroup
                {
                    LinkName = Path.GetFileNameWithoutExtension(link),
                    AppId = appId ?? string.Empty,
                    GroupName = group
                });
            }

            return found;
        }

        /// <summary>
        /// What the taskbar's shortcuts look like right now: each one's name, size
        /// and last change, from a single listing of the folder. No shortcut is
        /// opened, so it costs next to nothing beside <see cref="Scan"/>, and it
        /// tells when a reading of that has gone stale: a group pinned, unpinned or
        /// renamed changes it. So does a group deleted or made again with its button
        /// still on the taskbar, which no shortcut tells of (issue #45): the folder
        /// the groups live in does, by when something in it last came or went.
        /// </summary>
        public static string Stamp() => Stamp(PinFolder) + GroupsStamp(Paths.ConfigPath);

        /// <summary>When a group was last made, deleted or renamed in <paramref name="folder"/>.</summary>
        public static string GroupsStamp(string folder)
        {
            try { return "groups|" + Directory.GetLastWriteTimeUtc(folder).Ticks; }
            catch { return string.Empty; }
        }

        /// <summary>As <see cref="Stamp()"/>, for the shortcuts in <paramref name="folder"/>.</summary>
        public static string Stamp(string folder)
        {
            try
            {
                var dir = new DirectoryInfo(folder);
                if (!dir.Exists) return string.Empty;

                var stamp = new StringBuilder();
                foreach (FileInfo link in dir.EnumerateFiles("*.lnk").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                    stamp.Append(link.Name).Append('|').Append(link.Length).Append('|')
                         .Append(link.LastWriteTimeUtc.Ticks).Append(';');
                return stamp.ToString();
            }
            catch { return string.Empty; }
        }

        /// <summary>
        /// The group a taskbar button opens, given the AppUserModelID that button
        /// reports, or null if it is not one of ours.
        ///
        /// The four attempts run strongest first. Matching the button's ID against a
        /// shortcut's own ID is exact and covers every group that was never renamed.
        /// The two after it each cover one side of a rename: the shortcut file keeps
        /// its old name while its argument is updated, or the file is renamed while
        /// the argument stays. The last is the button's ID taken at face value, and
        /// it is only accepted if a group by that name really exists, so a stale ID
        /// can never open something the user did not mean.
        /// </summary>
        public static string? Resolve(string buttonAppId, IReadOnlyList<PinnedGroup> pins)
        {
            if (string.IsNullOrEmpty(buttonAppId)) return null;
            if (!buttonAppId.StartsWith(Category.AppIdPrefix, StringComparison.OrdinalIgnoreCase))
                return null;

            string suffix = buttonAppId[Category.AppIdPrefix.Length..].Trim();

            foreach (var p in pins)
            {
                if (string.Equals(p.AppId, buttonAppId, StringComparison.OrdinalIgnoreCase))
                    return p.GroupName;
            }

            foreach (var p in pins)
            {
                if (string.Equals(p.GroupName, suffix, StringComparison.OrdinalIgnoreCase))
                    return p.GroupName;
            }

            foreach (var p in pins)
            {
                if (string.Equals(p.LinkName, suffix, StringComparison.OrdinalIgnoreCase))
                    return p.GroupName;
            }

            return suffix.Length > 0 && GroupExists(suffix) ? suffix : null;
        }

        /// <summary>
        /// The group a taskbar button opens, going by the name the button reads out,
        /// or null if no pinned group goes by it. For a taskbar that gives its
        /// buttons no AppUserModelID to read, as Windows 10's may not.
        ///
        /// A pinned button is named after its shortcut. While something of its own
        /// runs, Windows adds " - " and how many windows, in the language of the
        /// system, so only what comes before that is compared.
        /// </summary>
        public static string? ResolveByButtonName(string buttonName, IReadOnlyList<PinnedGroup> pins)
        {
            string name = (buttonName ?? string.Empty).Trim();
            if (name.Length == 0) return null;

            PinnedGroup? best = null;
            foreach (var p in pins)
            {
                if (p.LinkName.Length == 0) continue;
                bool exact = string.Equals(name, p.LinkName, StringComparison.OrdinalIgnoreCase);
                bool running = name.StartsWith(p.LinkName + " - ", StringComparison.OrdinalIgnoreCase);
                if (!exact && !running) continue;
                if (exact) return p.GroupName;
                // "Web - Tools" and "Web" both pinned: the longer name is the one meant.
                if (best is null || p.LinkName.Length > best.LinkName.Length) best = p;
            }
            return best?.GroupName;
        }

        /// <summary>
        /// Every AppUserModelID a taskbar button for <paramref name="groupName"/> may
        /// carry, mirroring <see cref="Resolve"/>: the current name's default ID plus
        /// the ID and legacy link-name ID of every pinned shortcut launching that group.
        /// </summary>
        public static List<string> CandidateAppIds(string groupName, IReadOnlyList<PinnedGroup> pins)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new List<string>();
            void Add(string? id)
            {
                if (string.IsNullOrWhiteSpace(id)) return;
                string trimmed = id.Trim();
                if (trimmed.StartsWith(Category.AppIdPrefix, StringComparison.OrdinalIgnoreCase) && seen.Add(trimmed))
                    ids.Add(trimmed);
            }

            if (!string.IsNullOrWhiteSpace(groupName))
                Add(Category.AppIdPrefix + groupName.Trim());

            if (pins is not null)
            {
                foreach (var p in pins)
                {
                    if (!string.Equals(p.GroupName, groupName, StringComparison.OrdinalIgnoreCase)) continue;
                    Add(p.AppId);
                    if (!string.IsNullOrWhiteSpace(p.LinkName))
                        Add(Category.AppIdPrefix + p.LinkName.Trim());
                }
            }

            return ids;
        }

        /// <summary>
        /// The AppUserModelID of every shortcut of ours pinned to the taskbar, groups
        /// and taskbar separators alike. A separator's shortcut names no group, so
        /// <see cref="Scan"/> leaves it out; this is how the pin assistant tells
        /// whether one is on the taskbar yet.
        /// </summary>
        public static HashSet<string> PinnedAppIds()
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] links;
            try
            {
                string folder = PinFolder;
                if (!Directory.Exists(folder)) return ids;
                links = Directory.GetFiles(folder, "*.lnk");
            }
            catch { return ids; }

            foreach (string link in links)
            {
                if (ShellLink.TryReadPinnedShortcut(link, requireArguments: false, out string target, out _, out string appId)
                    && IsOurFlyout(target) && !string.IsNullOrEmpty(appId))
                    ids.Add(appId);
            }
            return ids;
        }

        internal static bool IsOurFlyout(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            try
            {
                // The Store package's shortcuts point at the flyout's alias instead.
                string file = Path.GetFileName(target);
                return string.Equals(file, "TaskbarGroups.Background.exe", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(file, Path.GetFileName(AppPackage.PanelAlias), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>True if the group still has a readable configuration on disk.</summary>
        public static bool GroupExists(string groupName)
        {
            try
            {
                return File.Exists(Path.Combine(Paths.ConfigPath, groupName, "ObjectData.xml"));
            }
            catch { return false; }
        }
    }
}
