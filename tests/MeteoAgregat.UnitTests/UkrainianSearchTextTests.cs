using MeteoAgregat.Infrastructure.Geocoding;

namespace MeteoAgregat.UnitTests;

public sealed class UkrainianSearchTextTests
{
    [Theory]
    [InlineData("Київ", "?!")]
    [InlineData("—", "?!")]
    [InlineData("Львів", "ььь")]
    public void EmptySearchKeysDoNotMatchEverything(string name, string query) =>
        Assert.Equal(4, UkrainianSearchText.MatchRank(name, query));

    [Theory]
    [InlineData("Київ", "Kyiv")]
    [InlineData("КИЇВ", "KYIV")]
    [InlineData("Житомир", "Zhytomyr")]
    [InlineData("Станишівка", "Stanyshivka")]
    [InlineData("Станишівки", "Stanyshivky")]
    [InlineData("Коростків", "Korostkiv")]
    [InlineData("Хоростків", "Khorostkiv")]
    [InlineData("Львів", "Lviv")]
    [InlineData("Одеса", "Odesa")]
    [InlineData("Єнакієве", "Yenakiieve")]
    [InlineData("Їжаківка", "Yizhakivka")]
    [InlineData("Йосипівка", "Yosypivka")]
    [InlineData("Юр’ївка", "Yurivka")]
    [InlineData("Яготин", "Yahotyn")]
    [InlineData("Згурівка", "Zghurivka")]
    [InlineData("Ґалаґанівка", "Galaganivka")]
    [InlineData("Гадяч", "Hadiach")]
    [InlineData("Щастя", "Shchastia")]
    [InlineData("Біла Церква", "Bila Tserkva")]
    [InlineData("Мар'їнка", "Marinka")]
    [InlineData("Ново-Єгорівка", "Novo-Yehorivka")]
    public void OfficialTransliterationPreservesSpellingRatherThanGuessingLocation(string original, string expected) =>
        Assert.Equal(expected, UkrainianSearchText.Alternative(original));

    [Theory]
    [InlineData("")]
    [InlineData("Ки")]
    [InlineData("London")]
    [InlineData("Berlin")]
    [InlineData("Киёв")]
    [InlineData("東京")]
    public void NoUnnecessaryAlternativeForShortLatinOrUnsupportedInput(string query) =>
        Assert.Null(UkrainianSearchText.Alternative(query));

    [Fact]
    public void ExactNamesRankAheadOfPrefixesAndDistinctNamesDoNotBecomeAliases()
    {
        Assert.True(UkrainianSearchText.MatchRank("Київ", "Київ") < UkrainianSearchText.MatchRank("Київка", "Київ"));
        Assert.Equal(1, UkrainianSearchText.MatchRank("Stanyshivka", "Станишівка"));
        Assert.Equal(4, UkrainianSearchText.MatchRank("Khorostkiv", "Коростків"));
        Assert.Equal(4, UkrainianSearchText.MatchRank("Stanyshivka", "Станишівки"));
    }
}
