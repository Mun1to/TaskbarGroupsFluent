using System.IO;
using TaskbarGroups.Core;
using Xunit;

// Issue #37: a group can be taken off the notification area from its own menu there.
public class CategoryTrayTests
{
    [Fact]
    public void TakingAGroupOffTheClockChangesNothingElse()
    {
        string dir = Path.Combine(Path.GetTempPath(), "tbgf-tray-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "ObjectData.xml"), """
                <?xml version="1.0"?>
                <Category><Name>Work</Name><ShortcutList><ProgramShortcut><FilePath>C:\Apps\one.exe</FilePath><name>One</name><Arguments>-a</Arguments></ProgramShortcut></ShortcutList>
                <Width>5</Width><IconScale>120</IconScale><TextScale>90</TextScale><GridIcon>true</GridIcon><ShowInTray>true</ShowInTray></Category>
                """);
            string before = Everything(new Category(dir));
            Assert.True(new Category(dir).ShowInTray);

            new Category(dir).SaveShowInTray(false);

            var after = new Category(dir);
            Assert.False(after.ShowInTray);
            after.ShowInTray = true;
            Assert.Equal(before, Everything(after));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string Everything(Category group)
    {
        using var text = new StringWriter();
        new System.Xml.Serialization.XmlSerializer(typeof(Category)).Serialize(text, group);
        return text.ToString();
    }
}
