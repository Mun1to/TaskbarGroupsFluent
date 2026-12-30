using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Serialization;

namespace TaskbarGroups.Core
{
    public static class Settings
    {
        public static string settingsPath = Path.Combine(AppPackage.DataRoot, "Settings.xml");
        public static string defaultSettingsPath;
        public static Setting settingInfo;

        static Settings()
        {
            defaultSettingsPath = settingsPath;
            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Settings.xml")))
            {
                settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Settings.xml");
            }
            else if (!File.Exists(settingsPath))
            {
                Directory.CreateDirectory(AppPackage.DataRoot);
                settingInfo = new Setting();
                writeXML();
                return;
            }

            System.Xml.Serialization.XmlSerializer reader =
            new System.Xml.Serialization.XmlSerializer(typeof(Setting));
            using (StreamReader file = new StreamReader(settingsPath))
            {
                settingInfo = ((Setting)reader.Deserialize(file)).Migrate();
                file.Close();
            }

            if (settingInfo.portableMode == true && !File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Settings.xml")))
            {
                settingInfo.portableMode = false;
                writeXML();
            }
            
        }

        /// <summary>
        /// Re-reads the settings file into <see cref="settingInfo"/>. The static
        /// constructor only runs once per process, so a long-lived process such as
        /// the hover watcher would otherwise never notice a change the app made.
        /// Failures are ignored on purpose: the file can be caught half-written, and
        /// keeping the previous values is better than throwing.
        /// </summary>
        public static void Reload()
        {
            try
            {
                if (!File.Exists(settingsPath)) return;

                var reader = new XmlSerializer(typeof(Setting));
                using (StreamReader file = new StreamReader(settingsPath))
                {
                    if (reader.Deserialize(file) is Setting fresh) settingInfo = fresh.Migrate();
                }
            }
            catch { /* a partial read just means we keep what we had */ }
        }

        public static void writeXML()
        {
            try
            {
                System.Xml.Serialization.XmlSerializer writer =
                new System.Xml.Serialization.XmlSerializer(typeof(Setting));

                using (FileStream file = System.IO.File.Create(settingsPath))
                {
                    writer.Serialize(file, settingInfo);
                    file.Close();
                }
            }
            catch (IOException e)
            {
                throw new IOException(
                    "Settings.xml may be open in another program.\r\n\r\nError: " + e.Message, e);
            }
        }
    }

    /// <summary>The ways the panel can come and go.</summary>
    public static class PanelAnimation
    {
        /// <summary>It appears and disappears at once.</summary>
        public const string None = "none";

        /// <summary>It rises a short way into place while the apps fade in.</summary>
        public const string Peek = "peek";

        /// <summary>It slides out from behind the taskbar, as the Start menu does.</summary>
        public const string Rise = "rise";

        /// <summary>
        /// What 1.11.0 wrote for a panel that rises with its icons coming up after it. Those
        /// are two settings now, see <see cref="Setting.Migrate"/>.
        /// </summary>
        internal const string RiseWithIcons = "apps";

        public static readonly string[] All = { None, Peek, Rise };
    }

    /// <summary>The ways the icons can come into the panel as it opens (issue #37).</summary>
    public static class IconAnimation
    {
        /// <summary>They are part of the panel and come with it.</summary>
        public const string None = "none";

        /// <summary>They slide up into place all at once.</summary>
        public const string Together = "together";

        /// <summary>They slide up into place one just after another.</summary>
        public const string InTurn = "turn";

        public static readonly string[] All = { None, Together, InTurn };
    }

    /// <summary>The menus a right click on a program of a group can show.</summary>
    public static class ProgramMenu
    {
        /// <summary>The one Windows makes, with what other programs add to it.</summary>
        public const string Windows = "windows";

        /// <summary>A short one of the app's own, with Windows' behind "Show more options" (issue #37).</summary>
        public const string Modern = "modern";

        public static readonly string[] All = { Windows, Modern };
    }

    [Serializable()]
    public class Setting
    {
        [XmlElement]
        public bool portableMode { get; set; } = false;

        /// <summary>
        /// Open a group by resting the cursor on its taskbar icon, no click needed.
        /// Off by default: it needs a resident watcher process, and nobody should
        /// end up with a background process they never asked for.
        /// </summary>
        [XmlElement]
        public bool hoverToOpen { get; set; } = false;

        /// <summary>
        /// How long the cursor must rest on the icon before the group opens.
        /// Without a delay, merely crossing the taskbar on the way to the clock
        /// would fire groups the user never meant to open.
        /// </summary>
        [XmlElement]
        public int hoverDelayMs { get; set; } = 400;

        /// <summary>
        /// Keep one panel loaded at all times, so that even the first click after
        /// signing in opens a group at once (issue #11). Off by default for the same
        /// reason as <see cref="hoverToOpen"/>: it runs the resident program by the
        /// clock, and it holds a loaded panel the whole time.
        /// </summary>
        [XmlElement]
        public bool instantOpen { get; set; } = false;

        /// <summary>
        /// Hide the icon of the resident program by the clock (issue #14). The program
        /// keeps doing whatever it runs for; only its icon goes, and the app's settings
        /// are where it comes back.
        /// </summary>
        [XmlElement]
        public bool hideTrayIcon { get; set; } = false;

        /// <summary>What the panel is made of, one of <see cref="PanelLooks"/>. A group can have its own.</summary>
        [XmlElement]
        public string panelLook { get; set; } = PanelLooks.Glass;

        /// <summary>
        /// How the panel comes and goes, one of <see cref="PanelAnimation"/>. None by
        /// default: it is a matter of taste, and the panel has always appeared at once.
        /// </summary>
        [XmlElement]
        public string panelAnimation { get; set; } = PanelAnimation.None;

        /// <summary>
        /// How the icons come into the panel, one of <see cref="IconAnimation"/>, whichever
        /// way the panel itself comes in. None by default, for the same reason.
        /// </summary>
        [XmlElement]
        public string iconAnimation { get; set; } = IconAnimation.None;

        /// <summary>Puts what an earlier version wrote in the words of this one.</summary>
        internal Setting Migrate()
        {
            if (panelAnimation == PanelAnimation.RiseWithIcons)
            {
                panelAnimation = PanelAnimation.Rise;
                iconAnimation = IconAnimation.InTurn;
            }
            return this;
        }

        /// <summary>
        /// The menu of a program in the panel, one of <see cref="ProgramMenu"/>. Windows'
        /// own by default: it has always been that one, and what somebody uses from it
        /// must not end up a click further away by itself.
        /// </summary>
        [XmlElement]
        public string programMenu { get; set; } = ProgramMenu.Windows;

        /// <summary>Mark the programs of a group that are open, as the taskbar does (issue #37).</summary>
        [XmlElement]
        public bool showRunning { get; set; } = true;

        /// <summary>Show the windows of an open program when the mouse rests on it in the panel, as the taskbar does.</summary>
        [XmlElement]
        public bool windowPreviews { get; set; } = true;

        /// <summary>
        /// Look for a new version when the app opens (issue #36). On by default, as it
        /// always was; the button in the settings and in the bottom bar still looks
        /// whenever asked.
        /// </summary>
        [XmlElement]
        public bool checkUpdatesOnStart { get; set; } = true;

        /// <summary>"system" to follow Windows' light or dark mode, or "light" / "dark".</summary>
        [XmlElement]
        public string theme { get; set; } = UiPreferences.System;

        /// <summary>"system" to follow Windows' display language, or an explicit supported language code.</summary>
        [XmlElement]
        public string language { get; set; } = UiPreferences.System;
    }
}

