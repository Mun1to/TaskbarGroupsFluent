using System.IO;
using System.Xml.Serialization;
using TaskbarGroups.Core;
using Xunit;

// Issue #36: the look for a new version as the app opens can be turned off.
public class UpdateSettingTests
{
    [Fact]
    public void UpdatesAreStillLookedForWhenTheSettingIsMissing()
    {
        using var reader = new StringReader("<?xml version=\"1.0\"?><Setting><hoverToOpen>true</hoverToOpen></Setting>");
        var setting = (Setting)new XmlSerializer(typeof(Setting)).Deserialize(reader)!;
        Assert.True(setting.checkUpdatesOnStart);
    }

    [Fact]
    public void TurningItOffIsKept()
    {
        using var reader = new StringReader("<?xml version=\"1.0\"?><Setting><checkUpdatesOnStart>false</checkUpdatesOnStart></Setting>");
        var setting = (Setting)new XmlSerializer(typeof(Setting)).Deserialize(reader)!;
        Assert.False(setting.checkUpdatesOnStart);
    }
}

// Issue #37: how the panel comes in and how its icons do are two settings since 1.12.0.
public class AnimationSettingTests
{
    [Theory]
    [InlineData("apps", PanelAnimation.Rise, IconAnimation.InTurn)] // the one that was both, in 1.11.0
    [InlineData("rise", PanelAnimation.Rise, IconAnimation.None)]
    [InlineData("peek", PanelAnimation.Peek, IconAnimation.None)]
    [InlineData("none", PanelAnimation.None, IconAnimation.None)]
    public void WhatWasPickedBeforeStillMovesTheSame(string saved, string panel, string icons)
    {
        using var reader = new StringReader($"<?xml version=\"1.0\"?><Setting><panelAnimation>{saved}</panelAnimation></Setting>");
        Setting setting = ((Setting)new XmlSerializer(typeof(Setting)).Deserialize(reader)!).Migrate();
        Assert.Equal(panel, setting.panelAnimation);
        Assert.Equal(icons, setting.iconAnimation);
        Assert.Contains(setting.panelAnimation, PanelAnimation.All);
    }
}
