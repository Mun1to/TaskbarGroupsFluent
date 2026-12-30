using System.Drawing;
using TaskbarGroups.Core;
using Xunit;

public class PanelLooksTests
{
    [Theory]
    [InlineData("", "solid", "solid")]
    [InlineData(null, "accent", "accent")]
    [InlineData("glass", "solid", "glass")]
    [InlineData("a look of a later version", "solid", "solid")]
    [InlineData("", "another", "glass")]
    public void AGroupHasItsOwnLookOrTheOneOfTheSettings(string own, string settings, string look)
    {
        string was = Settings.settingInfo.panelLook;
        try
        {
            Settings.settingInfo.panelLook = settings;
            Assert.Equal(look, PanelLooks.Of(own));
        }
        finally { Settings.settingInfo.panelLook = was; }
    }

    [Fact]
    public void OnlyTheAccentIsTheSameInBothThemes()
    {
        Assert.False(PanelLooks.Colours(PanelLooks.Solid, lightTheme: true).Dark);
        Assert.True(PanelLooks.Colours(PanelLooks.Solid, lightTheme: false).Dark);
        Assert.Equal(PanelLooks.Colours(PanelLooks.Accent, true), PanelLooks.Colours(PanelLooks.Accent, false));
        // Whatever accent this PC has, white text reads on it.
        Assert.InRange(PanelLooks.WhiteOn(PanelLooks.Colours(PanelLooks.Accent, true).Back), 4.5, 21);
    }

    [Theory]
    [InlineData(0x000000, 21)]
    [InlineData(0xFFFFFF, 1)]
    [InlineData(0x767676, 4.54)]
    public void ContrastIsMeasuredAsWcagDoes(int colour, double contrast)
        => Assert.Equal(contrast, PanelLooks.WhiteOn(Color.FromArgb(colour)), 2);
}
