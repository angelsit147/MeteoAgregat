using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;

namespace MeteoAgregat.UnitTests;

public sealed class WeatherVotingTests
{
    private readonly WeatherConditionVoting voting = new(new(new()));

    private static ConditionInput Input(
        WeatherProviderId id,
        WeatherCondition? condition,
        double? temp,
        bool? day = true
    ) =>
        new(
            id,
            condition,
            MetricQuality.Available,
            temp,
            day,
            day is null ? MetricQuality.Missing : MetricQuality.Available
        );

    [Fact]
    public void MajorityWinsAndDayFollowsTheChosenCategory()
    {
        var result = voting.Vote(
            [
                Input(WeatherProviderId.OpenMeteo, WeatherCondition.Rain, 10, false),
                Input(WeatherProviderId.OpenWeather, WeatherCondition.Clear, 12),
                Input(WeatherProviderId.WeatherApi, WeatherCondition.Rain, 15),
            ],
            12
        );
        Assert.Equal(WeatherCondition.Rain, result.Value);
        Assert.False(result.IsDay);
        Assert.False(result.Tie);
        Assert.True(result.Disagreement);
        Assert.Equal(3, result.SourceIds.Count);
    }

    [Theory]
    [InlineData(13d, WeatherProviderId.OpenWeather)]
    [InlineData(12d, WeatherProviderId.OpenMeteo)]
    [InlineData(null, WeatherProviderId.OpenMeteo)]
    public void TiesUseTemperatureThenStableProviderId(double? temp, WeatherProviderId expected)
    {
        var inputs = new[]
        {
            Input(WeatherProviderId.OpenMeteo, WeatherCondition.Clear, 10),
            Input(WeatherProviderId.OpenWeather, WeatherCondition.Rain, 14),
        };
        var result = voting.Vote(inputs.Reverse(), temp);
        Assert.True(result.Tie);
        Assert.Equal(expected, result.SelectedProvider);
    }

    [Fact]
    public void UnknownMissingDayAndConflictingDuplicatesCannotInventClearOrExtraVotes()
    {
        var input = Input(WeatherProviderId.WeatherApi, WeatherCondition.Snow, null, null);
        var result = voting.Vote(
            [Input(WeatherProviderId.OpenMeteo, WeatherCondition.Unknown, null), input, input],
            null
        );
        Assert.Equal(WeatherCondition.Snow, result.Value);
        Assert.Null(result.IsDay);
        Assert.Single(result.SourceIds);
        Assert.Null(voting.Vote([input, input with { Condition = WeatherCondition.Rain }], null).Value);
        Assert.Null(voting.Vote([], null).Value);
    }
}
