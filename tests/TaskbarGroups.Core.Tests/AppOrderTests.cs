using System.Globalization;
using TaskbarGroups.Core;
using Xunit;

public class AppOrderTests
{
    // A line is a separator.
    private static string Sorted(string names)
        => string.Join(",", AppOrder.ByName(names.Split(','), n => n == "-" ? null : n));

    [Theory]
    [InlineData("Word,Excel,access", "access,Excel,Word")]
    [InlineData("App 10,App 2,App 1", "App 1,App 2,App 10")]
    [InlineData("Zoom,-,Word,Excel,-,B,A", "Zoom,-,Excel,Word,-,A,B")] // each section on its own
    [InlineData("-,B,A,-", "-,A,B,-")]
    [InlineData("-,-", "-,-")]
    [InlineData("Uno", "Uno")]
    public void AppsGoFromAToZWithinTheirSection(string before, string after) => Assert.Equal(after, Sorted(before));

    [Fact] // Not by the number of the letter: an accent does not send a name to the end.
    public void AnAccentIsTheSameLetter()
    {
        CultureInfo was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("es-ES");
            Assert.Equal("Álbum,Bloc,Ñu,Oro", Sorted("Oro,Ñu,Bloc,Álbum"));
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.Equal("Блокнот,Ёлка,Игры,Excel", Sorted("Excel,Игры,Ёлка,Блокнот"));
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    [Fact]
    public void TwoOfTheSameNameKeepTheirOrder()
    {
        var sorted = AppOrder.ByName(new[] { ("b", 1), ("a", 1), ("B", 2), ("a", 2) }, e => e.Item1);
        Assert.Equal(new[] { ("a", 1), ("a", 2), ("b", 1), ("B", 2) }, sorted);
    }
}
