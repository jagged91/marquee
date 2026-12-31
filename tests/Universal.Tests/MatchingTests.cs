using Universal.Library;
using Xunit;

public class MatchingTests
{
    static string? Best(string name, params string[] found) => Matching.Best(name, found.Select(f => (f, f)));
    [Fact] public void ASequelIsNotTheFirstGame() { Assert.Null(Best("Guild Wars", "Guild Wars 2", "Guild Wars 2: Janthir Wilds")); Assert.Null(Best("Borderlands 2", "Borderlands", "Borderlands 3")); Assert.Null(Best("Final Fantasy VII", "FINAL FANTASY VIII", "FINAL FANTASY")); }
    [Fact] public void AnotherGameInTheSeriesIsNotIt() => Assert.Null(Best("Assassin's Creed", "Assassin's Creed Unity", "Assassin's Creed Origins"));
    [Theory]
    [InlineData("Guild Wars", "Guild Wars Reforged")] [InlineData("Mass Effect", "Mass Effect Legendary Edition", false)] [InlineData("Skyrim Special Edition", "Skyrim")]
    [InlineData("The Witcher 3", "The Witcher® 3: Wild Hunt")] [InlineData("Batman Arkham City GOTY", "Batman: Arkham City - Game of the Year Edition")] [InlineData("DARK SOULS II", "Dark Souls 2")] [InlineData("Age of Empires", "Age of Empires: Definitive Edition")]
    public void AnotherEditionIs(string name, string found, bool same = true) => Assert.Equal(same ? found : null, Best(name, "Something Else", found));
    [Fact] public void TheExactNameComesFirst() => Assert.Equal("Portal", Best("Portal", "Portal 2", "Portal Reloaded", "Portal"));
    [Fact] public void TwoSubtitlesAreAGuess() => Assert.Null(Best("Civilization 6", "Civilization 6 Rise", "Civilization 6 Storm"));
    [Fact] public void ProgramsAreReadForWhatTheyNeed() => Assert.Contains(Matching.Imports(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe")), n => n.StartsWith("USER32", StringComparison.OrdinalIgnoreCase) || n.StartsWith("KERNEL", StringComparison.OrdinalIgnoreCase) || n.StartsWith("api-ms", StringComparison.OrdinalIgnoreCase));
}
