#nullable enable annotations

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// A group's icon on the desktop: a shortcut like the one that is pinned, whose panel
    /// opens beside it (see <see cref="ClickSource.OnDesktop"/>). It is known by what it
    /// opens and not by its name, so one the user renamed, or dragged there from the
    /// folder of the shortcuts, counts just the same.
    /// </summary>
    public static class DesktopShortcut
    {
        /// <summary>The shortcuts on the user's desktop that open this group.</summary>
        public static List<string> Of(string group)
        {
            var found = new List<string>();
            // Windows gives no folder for a desktop kept on a share that is off.
            if (ClickSource.DesktopFolder.Length == 0) return found;
            try
            {
                foreach (string link in Directory.EnumerateFiles(ClickSource.DesktopFolder, "*.lnk"))
                    if (ShellLink.TryReadTarget(link, out string target, out string arguments)
                        && PinnedGroups.IsOurFlyout(target)
                        && string.Equals(arguments.Trim().Trim('"'), group, StringComparison.OrdinalIgnoreCase))
                        found.Add(link);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return found;
        }

        /// <summary>Puts the group on the desktop, under its name, unless it is there already.</summary>
        public static void Add(Category group)
        {
            if (Of(group.Name).Count > 0) return;
            if (!Directory.Exists(ClickSource.DesktopFolder)) throw new DirectoryNotFoundException(ClickSource.DesktopFolder);
            string link = Free(NameOf(group.Name));
            group.InstallShortcut(link, FreshIcon(group.Name));
            Tell(SHCNE_CREATE, link);
        }

        /// <summary>
        /// Brings the icon up to date with a group that was called <paramref name="before"/>
        /// and has just been saved. Its place on the desktop is kept, and so is a name the
        /// user gave it: only the one it was given here follows the group's.
        /// </summary>
        public static void Renew(string before, Category group)
        {
            var links = Of(before);
            if (links.Count == 0) return;

            string icon = FreshIcon(group.Name), old = NameOf(before), now = NameOf(group.Name);
            foreach (string link in links)
            {
                group.InstallShortcut(link, icon);
                string shown = Path.GetFileNameWithoutExtension(link);
                if (string.Equals(old, now, StringComparison.Ordinal) || !string.Equals(shown, old, StringComparison.OrdinalIgnoreCase))
                {
                    Tell(SHCNE_UPDATEITEM, link);
                    continue;
                }
                File.Move(link, string.Equals(old, now, StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(ClickSource.DesktopFolder, now + ".lnk") : Free(now));
            }
        }

        /// <summary>Takes the group off the desktop, to the Recycle Bin.</summary>
        public static void Remove(string group, IntPtr owner)
        {
            foreach (string link in Of(group)) RecycleBin.Send(link, owner);
        }

        private static string NameOf(string group) => Path.GetFileNameWithoutExtension(Paths.ShortcutFileFor(group));

        // A file of that name on the desktop is somebody else's, and stays.
        private static string Free(string name)
        {
            string link = Path.Combine(ClickSource.DesktopFolder, name + ".lnk");
            for (int i = 2; File.Exists(link); i++) link = Path.Combine(ClickSource.DesktopFolder, $"{name} ({i}).lnk");
            return link;
        }

        /// <summary>
        /// A copy of the group's icon under a name not used before. Windows remembers the
        /// picture of an icon by its file, and goes on showing the old one of a file that
        /// changed until it restarts; one it has never seen it has to look at.
        /// </summary>
        private static string FreshIcon(string group)
        {
            string folder = Directory.CreateDirectory(Paths.DesktopIconsPath).FullName;
            string fresh = Path.Combine(folder, $"{group}-{DateTime.UtcNow.Ticks:x}.ico");
            File.Copy(Path.Combine(Paths.ConfigPath, group, "GroupIcon.ico"), fresh);

            foreach (string icon in Directory.GetFiles(folder, "*.ico"))
            {
                string name = Path.GetFileNameWithoutExtension(icon);
                int dash = name.LastIndexOf('-');
                if (dash < 0 || icon == fresh || !string.Equals(name[..dash], group, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(icon); } catch { /* being read; it goes the next time */ }
            }
            return fresh;
        }

        private static void Tell(int change, string link) => SHChangeNotify(change, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, link, IntPtr.Zero);

        private const int SHCNE_CREATE = 0x2, SHCNE_UPDATEITEM = 0x2000;
        private const uint SHCNF_PATHW = 0x5, SHCNF_FLUSHNOWAIT = 0x3000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int change, uint flags, string item, IntPtr other);
    }
}
