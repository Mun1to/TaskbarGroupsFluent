namespace TaskbarGroups.Core
{
    public class ProgramShortcut
    {
        public string FilePath { get; set; }
        public bool isWindowsApp { get; set; }

        public string name { get; set; } = "";
        public string Arguments = "";
        public string WorkingDirectory = Paths.exeString;

        /// <summary>
        /// The folder the program works in, when the user gave it one; null for its own.
        /// Not <see cref="WorkingDirectory"/>, which every group ever saved carries with
        /// the folder of this app in it, and which nothing reads.
        /// </summary>
        public string StartIn { get; set; }

        /// <summary>How its window opens, one of <see cref="WindowSize"/>; null for as it likes.</summary>
        public string OpensAs { get; set; }

        /// <summary>Start the program elevated. Windows asks for consent every time.</summary>
        public bool RunAsAdmin { get; set; }

        /// <summary>
        /// An icon the user picked for this entry instead of the one its app has
        /// (issue #15): the picture itself, as a PNG in base64 made by
        /// <see cref="PickedIcon.Encode"/>, so it travels with the group when it is
        /// exported, copied or renamed and survives the file it came from being
        /// deleted. Null for the automatic icon, and then the element is left out of
        /// ObjectData.xml altogether, so a file saved before it existed reads the
        /// same, and a version from before it ignores it and shows the automatic one.
        /// </summary>
        public string CustomIcon { get; set; }

        /// <summary>
        /// Whether it asks for more than being opened, which only a program can be given:
        /// Windows opens what comes from its own list with none of this.
        /// </summary>
        public bool HasStartOptions
            => !string.IsNullOrWhiteSpace(Arguments) || !string.IsNullOrWhiteSpace(StartIn) || !string.IsNullOrEmpty(OpensAs) || RunAsAdmin;

        /// <summary>What its file is remembered by, see <see cref="FileTrail"/>; null for what has none.</summary>
        public string Trail { get; set; }

        /// <summary>
        /// Where its file was before it was followed to where it is now. An update may set the
        /// folder of a program aside, put the new one in its place and then delete the old one:
        /// followed there, it would be lost with it.
        /// </summary>
        public string Before { get; set; }

        private bool HasFile => !isWindowsApp && !IsGroup && !IsSeparator && !IsShellItem && !string.IsNullOrWhiteSpace(FilePath);

        /// <summary>Remembers its file, to find it again if it moves. True if that is news.</summary>
        public bool NoteTrail()
        {
            if (!HasFile || FileTrail.Of(FilePath) is not { } now || now == Trail) return false;
            Trail = now;
            return true;
        }

        /// <summary>
        /// Goes with its file if that was renamed or moved, and takes its new name unless the
        /// user gave it one. True if it did. It asks the drive, which can take seconds.
        /// </summary>
        public bool Follow()
        {
            if (!HasFile || (Trail ?? Before) == null || IsThere(FilePath)) return false;
            string now = FileTrail.Where(Trail, FilePath), before = FilePath;
            if (now == null)
            {
                if (!IsThere(Before)) return false;
                (now, before) = (Before, null);
            }

            bool folder = System.IO.Directory.Exists(now);
            if (name == NameFor(FilePath, folder)) name = NameFor(now, folder);
            (FilePath, Before) = (now, before);
            return true;
        }

        private static bool IsThere(string path) => System.IO.File.Exists(path) || System.IO.Directory.Exists(path);

        /// <summary>One of its own, to change without touching this one.</summary>
        public ProgramShortcut Copy() => (ProgramShortcut)MemberwiseClone();

        /// <summary>Whether everything the user can set in its options is the same in both.</summary>
        public bool HasTheOptionsOf(ProgramShortcut other)
            => Same(name, other.name) && Same(Arguments, other.Arguments) && Same(StartIn, other.StartIn)
            && Same(OpensAs, other.OpensAs) && Same(CustomIcon, other.CustomIcon) && RunAsAdmin == other.RunAsAdmin;

        private static bool Same(string a, string b) => (a ?? "") == (b ?? "");

        // Read-only, so the XML serializer leaves it out of ObjectData.xml.
        public bool HasCustomIcon => !string.IsNullOrEmpty(CustomIcon);

        /// <summary>
        /// Marks an entry that is another group rather than a program: clicking it
        /// opens that group's own panel. Stored by name rather than by the path of
        /// the flyout, so it survives an export to another PC.
        /// </summary>
        public const string GroupPrefix = "group:";

        public static ProgramShortcut ForGroup(string groupName)
            => new ProgramShortcut { FilePath = GroupPrefix + groupName, name = groupName };

        // Read-only, so the XML serializer leaves them out of ObjectData.xml.
        public bool IsGroup
            => FilePath != null && FilePath.StartsWith(GroupPrefix, System.StringComparison.OrdinalIgnoreCase);

        public string GroupName => IsGroup ? FilePath.Substring(GroupPrefix.Length) : null;

        /// <summary>
        /// An entry for a file or folder on disk, made the same way whether it was
        /// picked with Browse… or dropped on the editor or on a panel: a file is
        /// named after itself without its extension, a folder after itself whole.
        /// </summary>
        public static ProgramShortcut ForPath(string path)
            => new ProgramShortcut
            {
                FilePath = path,
                isWindowsApp = false,
                name = NameFor(path, System.IO.Directory.Exists(path))
            };

        /// <summary>
        /// What a file or folder is called when nobody gave it a name. Never empty:
        /// in ".dsh" all of it is extension, and taking that away left nothing (issue
        /// #42). A folder has no extension to take away, so "v1.2" is not "v1".
        /// </summary>
        public static string NameFor(string path, bool isFolder)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            try
            {
                string own = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
                string bare = isFolder ? own : System.IO.Path.GetFileNameWithoutExtension(own);
                // A whole drive has no name of its own, only its path.
                return !string.IsNullOrWhiteSpace(bare) ? bare : own.Length > 0 ? own : path;
            }
            catch { return path; }
        }

        /// <summary>
        /// Marks an entry that is a line across the panel rather than something to
        /// open: it splits the apps into sections, with its name as an optional
        /// title over the line. A version from before it existed reads it as a
        /// program that is not there, which shows a blank icon and opens nothing.
        /// </summary>
        public const string SeparatorPath = "separator:";

        public static ProgramShortcut ForSeparator(string title = "")
            => new ProgramShortcut { FilePath = SeparatorPath, name = title ?? "" };

        public bool IsSeparator
            => FilePath != null && FilePath.Equals(SeparatorPath, System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Set on an entry read live from the folder a group shows (issue #9): the
        /// shell's name for it, which reaches what a path cannot, such as a Control
        /// Panel page. Such entries are made each time the panel opens and are never
        /// written to ObjectData.xml.
        /// </summary>
        [System.Xml.Serialization.XmlIgnore]
        public string ShellItem { get; set; }

        /// <summary>The shell entry is a folder, which may open beside the panel as a submenu.</summary>
        [System.Xml.Serialization.XmlIgnore]
        public bool IsShellFolder { get; set; }

        public bool IsShellItem => !string.IsNullOrEmpty(ShellItem);

        /// <summary>An entry for something in a folder a group shows.</summary>
        public static ProgramShortcut ForShellEntry(ShellEntry entry)
            => new ProgramShortcut
            {
                FilePath = entry.Id,
                name = entry.Name,
                ShellItem = entry.Id,
                IsShellFolder = entry.IsFolder
            };


        public ProgramShortcut() // needed for XML serialization
        {

        }

    }
}

