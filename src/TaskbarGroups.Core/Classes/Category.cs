using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace TaskbarGroups.Core
{
    public class Category
    {
        public string Name = "";
        public string ColorString = System.Drawing.ColorTranslator.ToHtml(Color.FromArgb(31, 31, 31));
        public bool allowOpenAll = false;
        public List<ProgramShortcut> ShortcutList;
        public bool IsSeparator = false;

        /// <summary>
        /// How many entries open something, leaving out the lines that split the
        /// panel. Read-only, so the XML serializer leaves it out of ObjectData.xml.
        /// </summary>
        public int AppCount => ShortcutList?.Count(ps => !ps.IsSeparator) ?? 0;
        public int Width; // not used aon
        public double Opacity = 10;
        public String HoverColor;

        /// <summary>
        /// Prefix of the AppUserModelID stamped on every pinned group shortcut.
        /// It is what tells a group's taskbar button apart from any other pinned
        /// icon, so the hover watcher reads it back to know which group to open.
        /// Changing it orphans every shortcut already pinned by a user.
        /// </summary>
        public const string AppIdPrefix = "tjackenpacken.taskbarGroup.menu.";
        public const string SeparatorAppIdPrefix = "tjackenpacken.taskbarGroup.separator.";
        public const string SeparatorArgument = "--taskbar-separator";
        public int IconSize = 30;
        public int Separation = 8;

        /// <summary>
        /// How the flyout lays out its apps: <see cref="PanelLayouts.Grid"/> wraps
        /// them into rows of <see cref="Width"/> columns, <see cref="PanelLayouts.Row"/>
        /// puts them all side by side and <see cref="PanelLayouts.Column"/> stacks
        /// them like a menu. Anything else reads as a grid, so a file written before
        /// this existed opens exactly as it always did.
        /// </summary>
        public string PanelLayout = PanelLayouts.Grid;

        /// <summary>Each app's name under its icon, or beside it in a column.</summary>
        public bool ShowLabels = true;

        /// <summary>The group's name across the flyout, with a pencil to edit it.</summary>
        public bool ShowHeader = false;

        /// <summary>Where that name sits: <see cref="PanelLayouts.HeaderTop"/> or <see cref="PanelLayouts.HeaderBottom"/>.</summary>
        public string HeaderPosition = PanelLayouts.HeaderTop;

        /// <summary>Size of the flyout's icons, as a percentage of the normal size.</summary>
        public int IconScale = 100;

        /// <summary>
        /// Size of the apps' names in the flyout, as a percentage of the normal size
        /// (issue #36). On top of <see cref="IconScale"/>, which scales names and icons together.
        /// </summary>
        public int TextScale = 100;

        /// <summary>What the flyout is made of, one of <see cref="PanelLooks"/>; empty for what the settings say.</summary>
        public string PanelLook = "";

        /// <summary>
        /// The taskbar icon is built from the first apps in the group rather than
        /// picked by the user, so it has to be rebuilt whenever those apps change.
        /// </summary>
        public bool GridIcon = false;

        /// <summary>
        /// The letters its icon was made of, after their colour ("107C10:Dev"; no colour for
        /// the one of Windows), so they can be changed later. Empty for any other icon.
        /// </summary>
        public string IconLetters = "";

        /// <summary>
        /// The folder whose contents the panel shows instead of a list of apps
        /// (issue #9): a path, or a name the shell opens such as "shell:Downloads"
        /// or the Control Panel's class id. Empty for an ordinary group. What is in
        /// it is read each time the panel opens, so it is always current. A version
        /// from before it existed skips the field and shows the group's own list,
        /// which for a folder group is empty.
        /// </summary>
        public string FolderSource = "";

        /// <summary>The panel shows a folder rather than the group's own apps.</summary>
        public bool IsFolderGroup => !string.IsNullOrWhiteSpace(FolderSource);

        /// <summary>
        /// The group also has an icon of its own by the clock, in the notification
        /// area, which opens its panel there (issue #11). The resident program shows
        /// it, so ticking this is one of the reasons that program runs.
        /// </summary>
        public bool ShowInTray = false;

        /// <summary>
        /// Made up on the spot for a folder opened beside a panel, and never saved:
        /// it has no config folder, no shortcut and nothing to edit of its own.
        /// </summary>
        [XmlIgnore]
        public bool IsVirtual;

        /// <summary>
        /// The panel for a folder inside a folder group, looking like the group it
        /// opened from.
        /// </summary>
        public static Category ForFolder(string name, string source, Category look) => new Category
        {
            Name = name,
            FolderSource = source,
            IsVirtual = true,
            ShortcutList = new List<ProgramShortcut>(),
            PanelLayout = look.PanelLayout,
            ShowLabels = look.ShowLabels,
            ShowHeader = look.ShowHeader,
            HeaderPosition = look.HeaderPosition,
            IconScale = look.IconScale,
            TextScale = look.TextScale,
            PanelLook = look.PanelLook
        };

        Regex specialCharRegex = new Regex("[*'\",_&#^@]");

        private static int[] iconSizes = new int[] {16,32,64,128,256,512};
        private string path;

        public Category(string inputPath)
        {
            path = inputPath;
            // Use application's absolute path; (grabs the .exe)
            // Gets the parent folder of the exe and concats the rest of the path
            string fullPath;

            // Check if path is a full directory or part of a file name
            // Passed from the main shortcut client and the config client


            // This if won't ever be true, because the path passed in is a full path to a folder.
            /*
            if (System.IO.File.Exists(@Paths.path + @"\" + path + @"\ObjectData.xml"))
            {
                fullPath = @Paths.path + @"\" + path + @"\ObjectData.xml";
            }
            else
            {
            */
            fullPath = Path.GetFullPath(Path.Combine(inputPath, "ObjectData.xml"));
            /*
            }
            */

            System.Xml.Serialization.XmlSerializer reader =
                new System.Xml.Serialization.XmlSerializer(typeof(Category));
            using (StreamReader file = new StreamReader(fullPath))
            {
                Category category = (Category)reader.Deserialize(file);
                this.Name = NameIn(Path.GetDirectoryName(fullPath), category.Name);
                this.ShortcutList = category.ShortcutList;
                this.IsSeparator = category.IsSeparator;
                this.Width = category.Width;
                this.ColorString = category.ColorString;
                this.Opacity = category.Opacity;
                this.allowOpenAll = category.allowOpenAll;
                this.HoverColor = category.HoverColor;
                this.IconSize = category.IconSize;
                this.Separation = category.Separation;
                this.PanelLayout = category.PanelLayout;
                this.ShowLabels = category.ShowLabels;
                this.ShowHeader = category.ShowHeader;
                this.HeaderPosition = category.HeaderPosition;
                this.IconScale = category.IconScale;
                this.TextScale = category.TextScale;
                this.PanelLook = category.PanelLook ?? "";
                this.GridIcon = category.GridIcon;
                this.IconLetters = category.IconLetters ?? "";
                this.FolderSource = category.FolderSource ?? "";
                this.ShowInTray = category.ShowInTray;
            }

        }

        public String getPath()
        {
            return path;
        }

        public Category() // needed for XML serialization
        {

        }

        public static Category CreateSeparator(string name)
        {
            var separator = new Category
            {
                Name = name,
                IsSeparator = true,
                ShortcutList = new List<ProgramShortcut>()
            };

            using (Bitmap icon = CreateSeparatorIcon())
                separator.CreateConfig(icon);

            return separator;
        }

        private static Bitmap CreateSeparatorIcon()
        {
            var bitmap = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var shadow = new Pen(Color.FromArgb(190, 72, 72, 72), 8)
                       { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                using (var highlight = new Pen(Color.FromArgb(210, 224, 224, 224), 4)
                       { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                {
                    graphics.DrawLine(shadow, 124, 48, 124, 208);
                    graphics.DrawLine(highlight, 132, 48, 132, 208);
                }
            }

            return bitmap;
        }

        public void CreateConfig(Image groupImage)
        {
            try
            {
                //string filePath = path + @"\" + this.Name + "Group.exe";
                //
                // Directory and .exe
                //
                path = Path.Combine(Paths.ConfigPath, this.Name);
                System.IO.Directory.CreateDirectory(@path);

                //System.IO.File.Copy(@"config\config.exe", @filePath);

                foreach (var ps in ShortcutList ?? new List<ProgramShortcut>()) ps.NoteTrail();

                writeXML();

                //
                // Create .ico
                //

                Image img = ImageFunctions.ResizeImage(groupImage, 256, 256); // Resize img if too big
                img.Save(Path.Combine(path, "GroupImage.png"));

                if (GetMimeType(groupImage).ToString() == "*.PNG")
                {
                    createMultiIcon(groupImage, Path.Combine(path, "GroupIcon.ico"));
                }
                else
                {
                    using (FileStream fs = new FileStream(Path.Combine(path, "GroupIcon.ico"), FileMode.Create))
                    {
                        ImageFunctions.IconFromImage(img).Save(fs);
                        fs.Close();
                    }
                }


                InstallShortcut(Path.Combine(path, this.Name + ".lnk"));

                // Build the icon cache
                cacheIcons();

                // Move the freshly built .lnk to the shortcuts folder. overwrite:true
                // is essential when re-editing a group — otherwise File.Move throws
                // "cannot create a file that already exists" because the previous
                // save left a .lnk with the same name there.
                System.IO.File.Move(Path.Combine(path, this.Name + ".lnk"),
                    Paths.ShortcutFileFor(this.Name),
                    overwrite: true); // Move .lnk to correct directory
            }
            catch
            {
                // Surface failures to the caller (the editor) instead of swallowing them.
                throw;
            }
        }


        // Through shellLink.cs class, pass through into the function information on how to construct the icon
        // Needed due to needing to set a unique AppUserModelID so the shortcut applications don't stack on the taskbar with the main application
        // Tricks Windows to think they are from different applications even though they are from the same .exe
        // The pinned shortcut launches the background flyout with the group
        // name as its argument. A unique AppUserModelID keeps each pinned
        // group from stacking with the main app on the taskbar.
        internal void InstallShortcut(string file, string icon = null)
        {
            string folder = Path.Combine(Paths.ConfigPath, this.Name);
            ShellLink.InstallShortcut(
                Paths.PanelLauncher,
                (IsSeparator ? SeparatorAppIdPrefix : AppIdPrefix) + this.Name,
                "\"" + this.Name + "\"",
                folder,
                icon ?? Path.Combine(folder, "GroupIcon.ico"),
                file,
                IsSeparator ? SeparatorArgument : this.Name
            );
        }

        /// <summary>
        /// The name of the group kept in <paramref name="folder"/>. Among the user's own
        /// groups that is the folder's: it is what its button opens, and what editing and
        /// deleting it go by, so a file saying otherwise (a folder copied by hand, or one
        /// made to) would have them done to another folder.
        /// </summary>
        private static string NameIn(string folder, string written)
        {
            string own = Path.GetFileName(folder);
            bool usersOwn = string.Equals(Path.GetDirectoryName(folder),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(Paths.ConfigPath)), StringComparison.OrdinalIgnoreCase);
            return usersOwn && !string.Equals(own, written, StringComparison.OrdinalIgnoreCase) ? own : written;
        }

        /// <summary>
        /// Makes the group's shortcut again if it is gone: what a group brought back
        /// from the Recycle Bin needs to be pinned (issue #44).
        /// </summary>
        public void EnsureShortcut()
        {
            string file = Paths.ShortcutFileFor(this.Name);
            if (!File.Exists(file)) InstallShortcut(file);
        }

        /// <summary>
        /// Adds files and folders to the end of the group and saves it, with their
        /// icons cached: what dropping them on an open panel does. Only the list
        /// changes; the group's shortcut and its taskbar icon stay as they are, so
        /// nothing pinned has to be refreshed. Paths already in the group are
        /// skipped. Returns how many were added.
        /// </summary>
        public int AddAndSave(IEnumerable<string> paths)
        {
            ShortcutList ??= new List<ProgramShortcut>();
            var added = new List<ProgramShortcut>();
            foreach (string p in paths)
            {
                if (string.IsNullOrWhiteSpace(p) || !(File.Exists(p) || Directory.Exists(p))) continue;
                if (ShortcutList.Exists(s => string.Equals(s.FilePath, p, StringComparison.OrdinalIgnoreCase))) continue;
                var ps = ProgramShortcut.ForPath(p);
                ps.NoteTrail();
                ShortcutList.Add(ps);
                added.Add(ps);
            }
            if (added.Count == 0) return 0;

            path ??= Path.Combine(Paths.ConfigPath, Name);
            writeXML();
            foreach (var ps in added)
            {
                try { using (loadImageCache(ps)) { } }
                catch { /* the panel falls back to building it when it shows */ }
            }
            return added.Count;
        }

        /// <summary>
        /// Saves where files of a group are now, and what they are remembered by. The group is
        /// read again first and nothing else in it changes: the panel found this out some time
        /// after it opened, and the editor may have saved it since.
        /// </summary>
        /// <param name="found">Each path as the group has it, and the entry as it is now.</param>
        public static void SaveTrails(string group, IReadOnlyCollection<(string Was, ProgramShortcut Now)> found)
        {
            using (WholeFile.Hold(Path.Combine(Paths.ConfigPath, group, "ObjectData.xml")))
            {
                var saved = new Category(Path.Combine(Paths.ConfigPath, group));
                bool changed = false;
                foreach (var (was, now) in found)
                    foreach (var ps in saved.ShortcutList)
                    {
                        if (ps.isWindowsApp || !string.Equals(ps.FilePath, was, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ps.FilePath != now.FilePath && ps.name == ProgramShortcut.NameFor(was, Directory.Exists(now.FilePath))) ps.name = now.name;
                        ps.FilePath = now.FilePath;
                        ps.Trail = now.Trail;
                        ps.Before = now.Before;
                        changed = true;
                    }
                if (changed) saved.writeXML();
            }
        }

        /// <summary>
        /// Takes an entry out of the group and saves it: what the panel offers for an app that
        /// is no longer there. As with <see cref="AddAndSave"/>, only the list changes.
        /// </summary>
        public bool RemoveAndSave(ProgramShortcut entry)
        {
            int at = ShortcutList?.IndexOf(entry) ?? -1;
            if (at < 0) return false;
            path ??= Path.Combine(Paths.ConfigPath, Name);
            ShortcutList.RemoveAt(at);
            try { writeXML(); }
            catch { ShortcutList.Insert(at, entry); throw; }
            return true;
        }

        /// <summary>Puts an entry that was taken out back where it was, and saves the group.</summary>
        public void PutBackAndSave(ProgramShortcut entry, int at)
        {
            at = Math.Clamp(at, 0, ShortcutList.Count);
            ShortcutList.Insert(at, entry);
            try { writeXML(); }
            catch { ShortcutList.RemoveAt(at); throw; }
        }

        /// <summary>
        /// Puts the group's icon by the clock, or takes it away, and saves that alone:
        /// what its menu there does (issue #37). The resident program sees the file
        /// change and follows.
        /// </summary>
        public void SaveShowInTray(bool shown)
        {
            ShowInTray = shown;
            path ??= Path.Combine(Paths.ConfigPath, Name);
            writeXML();
        }

        private void writeXML() => WholeFile.WriteXml(Path.Combine(path, "ObjectData.xml"), this);

        private static void createMultiIcon(Image iconImage, string filePath)
        {


            var diffList = from number in iconSizes
                select new
                    {
                        number,
                        difference = Math.Abs(number - iconImage.Height)
                    };
            var nearestSize = (from diffItem in diffList
                          orderby diffItem.difference
                          select diffItem).First().number;

            List<Bitmap> iconList = new List<Bitmap>();

            while (nearestSize != 16)
            {
                iconList.Add(ImageFunctions.ResizeImage(iconImage, nearestSize, nearestSize));
                nearestSize = (int)Math.Round((decimal) nearestSize / 2);
            }

            using (var stream = new FileStream(filePath, FileMode.Create))
            {
                IconFactory.SavePngsAsIcon(iconList.ToArray(), stream);
            }
        }

        public Bitmap LoadIconImage() // Needed to access img without occupying read/write
        {
            string path = Path.Combine(Paths.ConfigPath, Name, "GroupImage.png");

            using (MemoryStream ms = new MemoryStream(System.IO.File.ReadAllBytes(path)))
                return new Bitmap(ms);
        }

        /// <summary>
        /// For a group about to be saved under another name: its icons go along, for the apps
        /// whose drive is not there to give them again.
        /// </summary>
        public static void BringIcons(string before, string now)
        {
            string from = Path.Combine(Paths.ConfigPath, before, "Icons"), to = Path.Combine(Paths.ConfigPath, now, "Icons");
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(from)) return;
            Directory.CreateDirectory(to);
            foreach (string icon in Directory.EnumerateFiles(from)) File.Copy(icon, Path.Combine(to, Path.GetFileName(icon)), true);
        }

        // Goal is to create a folder with icons of the programs pre-cached and ready to be read
        // Avoids having the icons need to be rebuilt everytime which takes time and resources
        public void cacheIcons()
        {
            if (IsSeparator || ShortcutList == null)
                return;

            // Defines the paths for the icons folder
            string path = Path.Combine(Paths.ConfigPath, this.Name);
            string iconPath = Path.Combine(path, "Icons");

            // An app that is not there has no icon to give any more: it keeps the one it had. If
            // it had none, none is saved, or it would keep that one once it is back.
            var kept = new Dictionary<string, byte[]>();
            foreach (var ps in ShortcutList)
            {
                if (ps.HasCustomIcon || TargetExists(ps)) continue;
                string had = generateCachePath(ps);
                kept[had] = File.Exists(had) ? File.ReadAllBytes(had) : null;
            }

            // Check and delete current icons folder to completely rebuild the icon cache
            // Only done on re-edits of the group and isn't done usually
            if (Directory.Exists(iconPath))
            {
                Directory.Delete(iconPath, true);
            }

            // Creates the icons folder inside of existing config folder for the group
            Directory.CreateDirectory(iconPath);

            // Loops through each shortcut added by the user and gets the icon
            // Writes the icon to the new folder in a .jpg format
            // Namign scheme for the files are done through Path.GetFileNameWithoutExtension()

            for (int i = 0; i < ShortcutList.Count; i++)
            {
                ProgramShortcut ps = ShortcutList[i];
                if (ps.IsSeparator) continue;
                string savePath = generateCachePath(ps);
                if (kept.TryGetValue(savePath, out byte[] had))
                {
                    if (had != null) File.WriteAllBytes(savePath, had);
                    continue;
                }
                using (Image img = ResolveShortcutImage(ps))
                    if (!IsNoIconYet(ps, img)) img?.Save(savePath, ImageFormat.Png);
            }
        }

        // Resolves the icon image for a shortcut directly from its target,
        // decoupled from any UI control. Used by both cacheIcons() and the
        // on-demand cache rebuild in loadImageCache().
        public static Image ResolveShortcutImage(ProgramShortcut shortcutObject, int size = 256)
        {
            string programPath = shortcutObject.FilePath;

            try
            {
                // The icon the user picked for this entry comes before anything the
                // app itself has (issue #15). One that no longer reads falls back to
                // the automatic icon rather than to an error.
                if (shortcutObject.HasCustomIcon)
                {
                    Image picked = PickedIcon.Decode(shortcutObject.CustomIcon);
                    if (picked != null) return picked;
                }

                // Another group: it wears that group's own icon.
                if (shortcutObject.IsGroup)
                {
                    string png = Path.Combine(Paths.ConfigPath, shortcutObject.GroupName, "GroupImage.png");
                    if (!File.Exists(png)) return GetErrorImage();
                    using var stream = new MemoryStream(File.ReadAllBytes(png));
                    using var loaded = Image.FromStream(stream);
                    return new Bitmap(loaded);
                }

                if (shortcutObject.isWindowsApp)
                {
                    // AppsFolder id (UWP or Win32): resolve through the shell's own
                    // image pipeline — correct for every app type. Fall back to the
                    // AppxManifest logo for older UWP-only entries.
                    Image shellIcon = AppCatalog.GetIcon(programPath, size);
                    if (shellIcon != null)
                        return shellIcon;
                    try { return handleWindowsApp.getWindowsAppIcon(programPath, true); }
                    catch { return GetErrorImage(); }
                }

                // A web app started through its browser's launcher, or a shortcut
                // to one: its icon is in the browser's profile, and the launcher's
                // own is just the browser's (issue #15).
                Image webApp = WebApps.IconFor(programPath, shortcutObject.Arguments, size);
                if (webApp != null)
                    return webApp;

                // High-resolution (256px) icon for files, folders and shortcuts,
                // free of the shortcut-arrow overlay.
                Image highRes = HighResIcon.GetIcon(programPath);
                if (highRes != null)
                    return highRes;

                // Fallbacks if the jumbo image list isn't available.
                if (Directory.Exists(programPath))
                    return handleFolder.GetFolderIcon(programPath).ToBitmap();
                return Icon.ExtractAssociatedIcon(programPath).ToBitmap();
            }
            catch
            {
                return GetErrorImage();
            }
        }

        // What stands for an icon that cannot be had: the outline of a window, in a grey
        // that reads on light and dark. It was a red cross, which looked like an error or
        // like a button to close something.
        public static Image GetErrorImage()
        {
            var bmp = new Bitmap(96, 96);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(Color.FromArgb(0x8A, 0x8A, 0x8A), 6))
            using (var window = new System.Drawing.Drawing2D.GraphicsPath())
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                window.AddArc(10, 16, 20, 20, 180, 90);
                window.AddArc(66, 16, 20, 20, 270, 90);
                window.AddArc(66, 60, 20, 20, 0, 90);
                window.AddArc(10, 60, 20, 20, 90, 90);
                window.CloseFigure();
                g.DrawPath(pen, window);
                g.DrawLine(pen, 10, 36, 86, 36);
            }
            return bmp;
        }

        /// <summary>
        /// The icon saved for <paramref name="ps"/> in this group's folder, or null if
        /// there is none yet. Only the group's own folder is read, never the app, so a
        /// panel can show at once even when an app lives on a drive that takes seconds
        /// to answer: a hard disk that has spun down, a network share, a USB drive
        /// (issue #14, measured: 22 s for a panel with one app on a share that does not
        /// answer, against 0.8 s without it).
        /// </summary>
        public Image CachedIcon(ProgramShortcut ps)
        {
            try
            {
                string cached = generateCachePath(ps);
                if (!File.Exists(cached)) return null;
                byte[] saved = File.ReadAllBytes(cached);
                using var stream = new MemoryStream(saved);
                using var loaded = Image.FromStream(stream);
                if (saved.Length < BlankPageSize && IsNoIconYet(ps, loaded)) return null;
                return new Bitmap(loaded);
            }
            catch
            {
                return null;
            }
        }

        // The blank page takes 1.8 KB as a PNG, and hardly any real icon so little: only those are looked at.
        private const int BlankPageSize = 4096;

        // An app Windows answered for with a blank page: it was not ready, or it was asked the
        // wrong way. Saved, it stayed for good, so it is not, and the next panel asks again.
        // A file with no program of its own does wear that page, and keeps it.
        private static bool IsNoIconYet(ProgramShortcut ps, Image icon)
            => icon != null && ps.isWindowsApp && !ps.HasCustomIcon && AppCatalog.IsBlankPage(icon);

        /// <summary>
        /// The group's taskbar icon rebuilt from the apps it holds: the first four
        /// non-separator entries whose icon is already cached, composed two by two.
        /// Cache only on purpose — opening the editor must not touch a drive that may
        /// be asleep — so a group with nothing cached keeps the image it has. (An app
        /// that failed to resolve is cached as the error tile, and shows as one here,
        /// as it does in the grid the editor composes.) Null when there is nothing
        /// to build from, and for a folder group, whose icon is the folder's own.
        /// </summary>
        public Bitmap BuildAutoIcon(int size = 256)
        {
            if (IsFolderGroup || ShortcutList is null) return null;

            var icons = new List<Image>();
            try
            {
                foreach (ProgramShortcut ps in ShortcutList.Where(ps => !ps.IsSeparator).Take(4))
                {
                    Image cached = CachedIcon(ps);
                    if (cached is not null) icons.Add(cached);
                }

                return icons.Count == 0 ? null : GroupIconGrid.Compose(icons, size);
            }
            finally
            {
                foreach (Image icon in icons) icon.Dispose();
            }
        }

        /// <summary>
        /// Whether opening the editor may replace this group's icon with one built
        /// from its apps: only an icon the app composed from them (<see cref="GridIcon"/>,
        /// recorded since 1.6.0, when the grid icon came in). An image, an emoji, the
        /// default initial or a folder's icon is the user's and is never touched; a
        /// file without the field reads as false, so no group saved before is either.
        /// </summary>
        public bool ShouldRebuildIcon => !IsFolderGroup && GridIcon;

        /// <summary>
        /// Whether the app, file, folder or group behind <paramref name="ps"/> is still there.
        /// It asks the drive it lives on, so it can take seconds: never on the way to
        /// showing a panel. What is no path, such as a web address, is Windows' to find.
        /// </summary>
        public static bool TargetExists(ProgramShortcut ps)
            => ps.IsSeparator || ps.IsShellItem ? true
             : ps.IsGroup ? File.Exists(Path.Combine(Paths.ConfigPath, ps.GroupName, "ObjectData.xml"))
             : ps.isWindowsApp ? AppCatalog.Has(ps.FilePath)
             : File.Exists(ps.FilePath) || Directory.Exists(ps.FilePath)
               || !string.IsNullOrWhiteSpace(ps.FilePath) && !Path.IsPathFullyQualified(ps.FilePath);

        // Try to load an iamge from the cache
        // Takes in a programPath (shortcut) and processes it to the proper file name
        public Image loadImageCache(ProgramShortcut shortcutObject)
        {

            String programPath = shortcutObject.FilePath;

            if (System.IO.File.Exists(programPath) || Directory.Exists(programPath) || shortcutObject.isWindowsApp
                || shortcutObject.IsGroup)
            {
                try
                {
                    // Try to construct the path like if it existed
                    // If it does, directly load it into memory and return it
                    // If not then it would throw an exception in which the below code would catch it
                    String cacheImagePath = generateCachePath(shortcutObject);

                    byte[] saved = System.IO.File.ReadAllBytes(cacheImagePath);
                    Image cached = Image.FromStream(new MemoryStream(saved));
                    if (saved.Length >= BlankPageSize || !IsNoIconYet(shortcutObject, cached)) return cached;
                    cached.Dispose();
                    throw new FileNotFoundException();
                }
                catch (Exception)
                {
                    // Try to recreate the cache icon image and catch and missing file/icon situations that may arise

                    // Checks if the original file even exists to make sure to not do any extra operations

                    // Same processing as above in cacheIcons()
                    String path = generateCachePath(shortcutObject);

                    // Resolve the icon directly from the target (decoupled from UI)
                    Image finalImage = ResolveShortcutImage(shortcutObject);

                    // Save the icon after it has been fetched by previous code,
                    // recreating the cache folder if it was removed.
                    if (IsNoIconYet(shortcutObject, finalImage)) return finalImage;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    finalImage.Save(path, ImageFormat.Png);

                    // Return the said image
                    return finalImage;
                }
            }
            else
            {
                return GetErrorImage();
            }
        }

        public String generateCachePath(ProgramShortcut ps)
        {
            /*
            return @Path.GetDirectoryName(Application.ExecutablePath) +
                        @"\config\" + this.Name + @"\Icons\" + ((shortcutObject.isWindowsApp) ? specialCharRegex.Replace(programPath, string.Empty) :
                        @Path.GetFileNameWithoutExtension(programPath)) + (Directory.Exists(programPath) ? "_FolderObjTSKGRoup.png" : ".png");
            */

            // A picked icon is part of the name, so picking another one, or going
            // back to the automatic one, is a different file and never shows the
            // old picture; and the same app twice with two icons keeps both. An
            // entry without one keeps the name it always had, so the icons already
            // saved still count.
            string key = ps.FilePath + ps.Arguments;
            if (ps.HasCustomIcon)
                key += "|icon:" + generateMD5Hash(ps.CustomIcon);

            return Path.Combine(Paths.ConfigPath, this.Name, "Icons", generateMD5Hash(key) + ".png");
        }

        public static string GetMimeType(Image i)
        {
            var imgguid = i.RawFormat.Guid;
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageDecoders())
            {
                if (codec.FormatID == imgguid)
                    return codec.FilenameExtension;
            }
            return "image/unknown";
        }

        public Color calculateHoverColor()
        {
            Color BackColor = ImageFunctions.FromString(ColorString);
            if (BackColor.R * 0.2126 + BackColor.G * 0.7152 + BackColor.B * 0.0722 > 255 / 2)
            {
                // Do prior calculations on darker colors to prevent color values going negative
                int backColorR = BackColor.R - 50 >= 0 ? BackColor.R - 50 : 0;
                int backColorG = BackColor.G - 50 >= 0 ? BackColor.G - 50 : 0;
                int backColorB = BackColor.B - 50 >= 0 ? BackColor.B - 50 : 0;

                //if backcolor is light, set hover color as darker
                return Color.FromArgb(BackColor.A, backColorR, backColorG, backColorB);
            }
            else
            {
                // Do prior calculations on darker colors to prevent color values going over 255
                int backColorR = BackColor.R + 50 <= 255 ? BackColor.R + 50 : 255;
                int backColorG = BackColor.G + 50 <= 255 ? BackColor.G + 50 : 255;
                int backColorB = BackColor.B + 50 <= 255 ? BackColor.B + 50 : 255;

                //light backcolor is light, set hover color as darker
                return Color.FromArgb(BackColor.A, (BackColor.R + 50), (BackColor.G + 50), (BackColor.B + 50));
            }
        }

        private String generateMD5Hash(String s)
        {
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] inputBytes = System.Text.Encoding.ASCII.GetBytes(s);
                byte[] hashBytes = md5.ComputeHash(inputBytes);


                StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < hashBytes.Length; i++)
                {
                     sb.Append(hashBytes[i].ToString("X2"));
                }
                return sb.ToString();
            }
        }

        //
        // END OF CLASS
        //

        public static void closeBackgroundApp(string path = "")
        {
            Process[] pname = Process.GetProcessesByName(Path.GetFileNameWithoutExtension("Taskbar Groups Background"));
            if (pname.Length != 0)
            {
                Process bkg = pname[0];

                Process p = new Process();
                if (path == "")
                {
                    path = Paths.BackgroundApplication;
                }
                p.StartInfo.FileName = path;
                p.StartInfo.Arguments = "exitApplicationModeReserved";
                p.Start();

                if(!bkg.WaitForExit(2000))
                {
                    bkg.Kill();
                }
            }
            
        }
    }
}

