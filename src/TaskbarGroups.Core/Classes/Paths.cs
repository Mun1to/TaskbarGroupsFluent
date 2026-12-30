using System;
using System.IO;
using System.Reflection;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Centralised access to the application's folders and key file paths.
    /// Pure path logic only — deploying the background executable and creating
    /// editor shortcuts is the responsibility of the host app (App.Bootstrapper),
    /// keeping the Core free of embedded resources and UI concerns.
    /// </summary>
    public static class Paths
    {
        /// <summary>The full path to the currently executing assembly.</summary>
        public static string exeString = Assembly.GetEntryAssembly()?.Location
                                         ?? Assembly.GetExecutingAssembly().Location;

        /// <summary>The folder in which the host executable resides.</summary>
        public static string exeFolder = AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>The folder of the executing assembly.</summary>
        public static string path = Path.GetDirectoryName(exeString);

        public static string defaultConfigPath;
        public static string defaultShortcutsPath;
        public static string defaultBackgroundPath;

        public static string ConfigPath = setupConfigPath();
        public static string ShortcutsPath = setupShortcutsPath();

        /// <summary>
        /// The .lnk file for a group inside <see cref="ShortcutsPath"/>. The "_" to
        /// space substitution mirrors how the shortcut is named when it is created.
        /// </summary>
        public static string ShortcutFileFor(string groupName)
            => Path.Combine(ShortcutsPath,
                System.Text.RegularExpressions.Regex.Replace(groupName, @"(_)+", " ") + ".lnk");

        /// <summary>
        /// Path to what opens a group's panel, and what pinned groups point at: the
        /// launcher, or the panel's own program in a build without it. The installer deploys it under
        /// a "Background" subfolder; the Store package keeps all three programs in
        /// one folder, because each carries its own copy of .NET and side by side
        /// they share it instead of doubling the download.
        /// </summary>
        public static string BackgroundApplication = FindBackgroundApplication();

        private static string FindBackgroundApplication()
        {
            string inSubfolder = Path.Combine(exeFolder, "Background", "TaskbarGroups.Background.exe");
            string beside = Path.Combine(exeFolder, "TaskbarGroups.Background.exe");
            return !File.Exists(inSubfolder) && File.Exists(beside) ? beside : inSubfolder;
        }

        /// <summary>
        /// Path to the panel's own program, for what is not a click: the watcher, which
        /// keeps one loaded and has to hold on to the process that is the panel. It kept
        /// its old name until the launcher took it, so that groups already pinned start
        /// the launcher without being pinned again (issue #37).
        /// </summary>
        public static string PanelProgram = PanelProgramBeside(BackgroundApplication);

        public static string PanelProgramBeside(string launcher)
        {
            string own = Path.Combine(Path.GetDirectoryName(launcher) ?? string.Empty, PanelProgramName);
            return File.Exists(own) ? own : launcher;
        }

        public const string PanelProgramName = "TaskbarGroups.Panel.exe";

        /// <summary>
        /// Path to the resident hover watcher, deployed alongside the main app.
        /// It is the only part of the product that keeps running on its own, and
        /// only while the hover-to-open setting is on.
        /// </summary>
        public static string HoverApplication =
            Path.Combine(exeFolder, "TaskbarGroups.Hover.exe");

        /// <summary>
        /// Path to the main app, from whichever piece is asking: the app and the
        /// watcher sit next to it, while the flyout lives one folder down in
        /// "Background" and has to look in its parent.
        /// </summary>
        public static string MainApplication
        {
            get
            {
                string here = Path.Combine(exeFolder, "TaskbarGroups.App.exe");
                return File.Exists(here)
                    ? here
                    : Path.GetFullPath(Path.Combine(exeFolder, "..", "TaskbarGroups.App.exe"));
            }
        }

        /// <summary>
        /// What a pinned group's shortcut starts: the flyout itself, or inside the
        /// Store package its execution alias, since the real path changes with
        /// every update and would leave the pin pointing at nothing.
        /// </summary>
        public static string PanelLauncher =>
            AppPackage.IsPackaged ? AppPackage.PanelAlias : BackgroundApplication;

        /// <summary>
        /// What "Edit group" starts with "--edit": the main app, or inside the Store
        /// package the flyout's alias again, because the Store allows a single alias
        /// per app; the flyout hands "--edit" on to the main app.
        /// </summary>
        public static string AppLauncher =>
            AppPackage.IsPackaged ? AppPackage.PanelAlias : MainApplication;

        /// <summary>
        /// Where the icons of the groups on the desktop are, apart from the groups
        /// themselves so that no exported group takes one along. See <see cref="DesktopShortcut"/>.
        /// </summary>
        public static string DesktopIconsPath
            => Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(ConfigPath)) ?? ConfigPath, "DesktopIcons");

        private static string setupConfigPath()
        {
            defaultConfigPath = Path.Combine(AppPackage.DataRoot, "config");

            string directoryPath = Settings.settingInfo.portableMode
                ? Path.Combine(exeFolder, "config")
                : defaultConfigPath;

            Directory.CreateDirectory(directoryPath);
            return directoryPath;
        }

        private static string setupShortcutsPath()
        {
            defaultShortcutsPath = Path.Combine(AppPackage.DataRoot, "Shortcuts");

            string directoryPath = Settings.settingInfo.portableMode
                ? Path.Combine(exeFolder, "Shortcuts")
                : defaultShortcutsPath;

            Directory.CreateDirectory(directoryPath);
            return directoryPath;
        }

        /// <summary>
        /// Where Windows keeps a shortcut for every taskbar pin. TBGF_PINNED_DIR points
        /// it somewhere else, only so the pin assistant can be tried without pinning
        /// anything for real.
        /// </summary>
        public static string TaskbarPinFolder
        {
            get
            {
                string test = Environment.GetEnvironmentVariable("TBGF_PINNED_DIR");
                return !string.IsNullOrWhiteSpace(test) ? test : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
            }
        }

        public static string OptimizationProfilePath
        {
            get
            {
                string directoryPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Jack Schierbeck", "taskbar-groups", "JITComp");
                Directory.CreateDirectory(directoryPath);
                return directoryPath;
            }
        }

    }
}
