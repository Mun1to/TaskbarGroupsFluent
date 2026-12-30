using TaskbarGroups.Core;
using Xunit;

public class GroupLettersTests
{
    [Theory]
    [InlineData("Juegos", "Ju")]
    [InlineData("juegos y cosas", "JC")]
    [InlineData("Trabajo de casa", "TC")]
    [InlineData("Games & more", "GM")]
    [InlineData("PC 2", "P2")]
    [InlineData("a b", "AB")]
    [InlineData("X", "X")]
    [InlineData("Игры и фото", "ИФ")]
    [InlineData("游戏", "游戏")]
    [InlineData("🎮 Juegos", "Ju")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void AGroupIsOfferedTwoLettersOfItsName(string name, string letters) => Assert.Equal(letters, GroupLetters.For(name));
}
