using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;

namespace MeteoAgregat.UnitTests;

public sealed class ForecastAggregationTests
{
    private readonly WeatherNormalizer normalizer = new(new());

    private ConsensusCalculator Calculator => new(normalizer, new(normalizer));

    internal static readonly DateTimeOffset Now = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);
    internal static readonly LocationRef Location = new(
        Guid.Parse("71692080-34df-4e29-8a01-986797ec6920"),
        new("open-meteo", "703448", "Київ", "Київ", "Україна", "UA", new(50.4546m, 30.5238m), "Europe/Kyiv")
    );

    public static IEnumerable<object[]> Examples()
    {
        yield return [new double?[] { 10, 12, 14, 20 }, 13d];
        yield return [new double?[] { 10, 12, 25 }, 12d];
        yield return [new double?[] { 10, 12 }, 11d];
        yield return [new double?[] { -8, -3, -1 }, -3d];
        yield return [new double?[] { -1, 1 }, 0d];
        yield return [new double?[] { -10, 10 }, 0d];
        yield return [new double?[] { -2.75, -0.5 }, -1.625d];
        yield return [new double?[] { 0, 0, 40 }, 0d];
        yield return [new double?[] { null, 5, null }, 5d];
        yield return [Array.Empty<double?>(), null!];
        yield return [new double?[] { 10, 12, 100 }, 11d];
        yield return [new double?[] { 10, 12, 65 }, 12d];
    }

    [Theory, MemberData(nameof(Examples))]
    public void MediansFollowSpecification(double?[] values, double? expected)
    {
        var input = values
            .Select((v, i) => new MetricInput((WeatherProviderId)i, v, MetricQuality.Available))
            .ToArray();
        var actual = Calculator.CalculateMetric(WeatherMetric.Temperature, input);
        Assert.Equal(expected, actual.Value);
        Assert.Equal(expected, Calculator.CalculateMetric(WeatherMetric.Temperature, input.Reverse()).Value);
        if (actual.Value.HasValue)
        {
            Assert.True(actual.Value >= actual.Min);
            Assert.True(actual.Value <= actual.Max);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void CountsAndSingleSourceFlagsAreMetricSpecific(int count)
    {
        var result = Calculator.CalculateMetric(
            WeatherMetric.Humidity,
            Enumerable
                .Range(0, count)
                .Select(i => new MetricInput((WeatherProviderId)i, 30 + i, MetricQuality.Available))
        );
        Assert.Equal(count, result.SourceCount);
        Assert.Equal(count < 3, result.ReducedSources);
        Assert.Equal(count == 1, result.SingleSource);
    }

    [Theory]
    [InlineData(MetricQuality.Missing)]
    [InlineData(MetricQuality.Invalid)]
    [InlineData(MetricQuality.Unsupported)]
    [InlineData(MetricQuality.UnknownUnit)]
    [InlineData(MetricQuality.Incompatible)]
    [InlineData(MetricQuality.LowerBound)]
    public void UnusableQualityCannotVoteEvenWithANumber(MetricQuality quality)
    {
        var result = Calculator.CalculateMetric(
            WeatherMetric.Temperature,
            [new(WeatherProviderId.OpenMeteo, 10, quality)]
        );
        Assert.Null(result.Value);
        Assert.Empty(result.SourceIds);
        Assert.True(result.Rejected);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-101)]
    [InlineData(71)]
    public void NumericSanityIsRevalidated(double value) =>
        Assert.Null(
            Calculator
                .CalculateMetric(
                    WeatherMetric.Temperature,
                    [new(WeatherProviderId.OpenMeteo, value, MetricQuality.Available)]
                )
                .Value
        );

    [Fact]
    public void VisibilityBoundsDuplicatesAndPrecisionArePreserved()
    {
        var calculator = Calculator;
        var exact = new MetricInput(WeatherProviderId.OpenMeteo, 12000.123456789, MetricQuality.Available);
        var result = calculator.CalculateMetric(
            WeatherMetric.Visibility,
            [exact, exact, new(WeatherProviderId.OpenWeather, 10000, MetricQuality.LowerBound)]
        );
        Assert.Equal(12000.123456789, result.Value);
        Assert.Equal(1, result.SourceCount);
        Assert.True(result.LowerBound);
        Assert.Equal(10000, result.Contributions[1].Value);
        Assert.Null(
            calculator
                .CalculateMetric(
                    WeatherMetric.Visibility,
                    [new(WeatherProviderId.OpenWeather, 10000, MetricQuality.LowerBound)]
                )
                .Value
        );
        var conflict = calculator.CalculateMetric(
            WeatherMetric.Temperature,
            [
                new(WeatherProviderId.OpenMeteo, 5, MetricQuality.Available),
                new(WeatherProviderId.OpenMeteo, 65, MetricQuality.Available),
            ]
        );
        Assert.Equal(0, conflict.SourceCount);
        Assert.Equal("duplicate_conflict", Assert.Single(conflict.Contributions).Reason);
    }

    [Theory]
    [InlineData("Etc/UTC", "2026-11-09T12:00:00Z")]
    [InlineData("UTC", "2026-11-09T12:00:00.0000001Z")]
    [InlineData("GMT", "2026-12-31T23:59:59Z")]
    [InlineData("Asia/Kolkata", "2026-12-31T20:00:00Z")]
    [InlineData("Europe/Kyiv", "2026-03-27T23:59:59Z")]
    [InlineData("Europe/Kyiv", "2026-10-23T23:59:59Z")]
    [InlineData("America/New_York", "2026-10-31T12:00:00Z")]
    public void GridUsesFutureUtcMultiplesAndFiveLocalDatesAcrossCalendarTransitions(string zoneId, string reference)
    {
        var now = DateTimeOffset.Parse(reference);
        var location = Location with
        {
            Location = Location.Location with
            {
                TimeZoneId = zoneId
            }
        };
        var grid = TimeAligner.CreateGrid(location, [], now);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), grid.LocalStartDate);
        Assert.Equal(
            grid.LocalStartDate.AddDays(5),
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(grid.EndExclusiveUtc, zone).DateTime)
        );
        Assert.All(grid.Slots, t =>
        {
            Assert.True(t >= now);
            Assert.True(t < grid.EndExclusiveUtc);
            Assert.Equal(0, t.UtcTicks % TimeSpan.FromHours(3).Ticks);
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime);
            Assert.InRange(date, grid.LocalStartDate, grid.LocalStartDate.AddDays(4));
        });
        Assert.All(grid.Slots.Skip(1).Zip(grid.Slots), p => Assert.Equal(TimeSpan.FromHours(3), p.First - p.Second));
        Assert.Equal(now.UtcTicks % TimeSpan.FromHours(3).Ticks == 0, grid.Slots[0] == now);
    }

    [Fact]
    public void TimeZonePriorityConflictsFallbackAndDstOverlapAreExplicit()
    {
        var unknown = Location with
        {
            Location = Location.Location with
            {
                TimeZoneId = null
            }
        };
        var om = Result(WeatherProviderId.OpenMeteo, [], "Europe/Kyiv");
        var api = Result(WeatherProviderId.WeatherApi, [], "Asia/Kolkata");
        var grid = TimeAligner.CreateGrid(unknown, [api, om], Now);
        Assert.Equal("Europe/Kyiv", grid.Zone.Id);
        Assert.True(grid.Zone.HasConflict);
        Assert.Equal("OpenMeteo", grid.Zone.Source);
        Assert.Equal("location", TimeAligner.CreateGrid(Location, [api], Now).Zone.Source);
        Assert.True(TimeAligner.CreateGrid(unknown, [], Now).Zone.IsFallback);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        var a = TimeZoneInfo.ConvertTime(DateTimeOffset.Parse("2026-10-25T00:00Z"), zone);
        var b = TimeZoneInfo.ConvertTime(DateTimeOffset.Parse("2026-10-25T01:00Z"), zone);
        Assert.Equal(a.DateTime, b.DateTime);
        Assert.NotEqual(a.Offset, b.Offset);
        Assert.NotEqual(a.UtcTicks, b.UtcTicks);
    }

    [Fact]
    public void AggregationRetainsEmptySlotsD4PerMetricCountsAndDoesNotInterpolateMetPeriods()
    {
        var times = TimeAligner.CreateGrid(Location, [], Now).Slots;
        var om = Result(WeatherProviderId.OpenMeteo, times.Select(t => Point(t, 10)).ToArray());
        var ow = Result(
            WeatherProviderId.OpenWeather,
            times
                .Select(t =>
                    Point(t, 12) with
                    {
                        HumidityPct = null,
                        VisibilityM = 10000,
                        Quality = Quality(
                            WeatherMetric.Humidity,
                            MetricQuality.Missing,
                            WeatherMetric.Visibility,
                            MetricQuality.LowerBound
                        ),
                    }
                )
                .ToArray()
        );
        var met = Result(
            WeatherProviderId.MetNorway,
            times
                .Where(t => t.Hour % 6 == 0)
                .Select(t =>
                    Point(t, 14) with
                    {
                        Condition = null,
                        Quality = Quality(WeatherMetric.Condition, MetricQuality.Unsupported),
                    }
                )
                .ToArray()
        );
        met = met with
        {
            Forecast = met.Forecast! with
            {
                Periods = [new(Now, Now.AddHours(6), WeatherCondition.Rain, true, "rain_day", MetricQuality.Available)],
            },
        };
        var api = Result(
            WeatherProviderId.WeatherApi,
            times.Where(t => t < Now.AddDays(2)).Select(t => Point(t, 20)).ToArray()
        );
        var result = Calculator.Calculate(Location, [api, met, ow, om], Now, Now);
        var near = result.Points.First();
        Assert.Equal(13, near.Metrics[WeatherMetric.Temperature].Value);
        Assert.Equal(4, near.Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(3, near.Metrics[WeatherMetric.Humidity].SourceCount);
        Assert.Equal(3, near.Condition.SourceIds.Count);
        Assert.Equal(WeatherCondition.Clear, near.Condition.Value);
        var gap = result.Points.First(p => p.ValidAtUtc.Hour % 6 != 0);
        Assert.DoesNotContain(WeatherProviderId.MetNorway, gap.Metrics[WeatherMetric.Temperature].SourceIds);
        var d4 = result.Points.Where(p => p.LocalDate == result.Range.LocalStartDate.AddDays(4)).ToArray();
        Assert.NotEmpty(d4);
        Assert.All(d4, p =>
            Assert.DoesNotContain(WeatherProviderId.WeatherApi, p.Metrics[WeatherMetric.Temperature].SourceIds)
        );
        Assert.Equal(5, result.Days.Count);
        Assert.Equal(times.Count, result.Points.Count);
        var empty = Calculator.Calculate(
            Location,
            [om with { Forecast = om.Forecast! with { Points = om.Forecast.Points.Skip(1).ToArray() } }],
            Now,
            Now
        );
        Assert.True(empty.Points[0].MissingTemperature);
        Assert.Equal(ForecastStatus.Partial, empty.Status);
        Assert.True(empty.ReducedSources);
        Assert.Equal(times[1], empty.Days[0].FirstAvailableAtUtc);
        Assert.Equal(10, empty.Days[0].MinTemperatureC);
        Assert.True(empty.Days[0].PartialCoverage);
    }

    [Theory]
    [InlineData(1, ForecastStatus.Degraded)]
    [InlineData(2, ForecastStatus.Degraded)]
    [InlineData(3, ForecastStatus.Complete)]
    [InlineData(4, ForecastStatus.Complete)]
    public void CompleteAndDegradedDependOnActualMetricsNotSuccessfulHttpCount(int count, ForecastStatus expected)
    {
        var slots = TimeAligner.CreateGrid(Location, [], Now).Slots;
        var results = Enumerable
            .Range(0, count)
            .Select(i => Result((WeatherProviderId)i, slots.Select(t => Point(t, 10 + i)).ToArray()))
            .ToArray();
        Assert.Equal(expected, Calculator.Calculate(Location, results, Now, Now).Status);
        Assert.Equal(
            Calculator.Calculate(Location, results, Now, Now).Points[0].Metrics[WeatherMetric.Temperature].Value,
            Calculator
                .Calculate(Location, results.Reverse().ToArray(), Now, Now)
                .Points[0]
                .Metrics[WeatherMetric.Temperature]
                .Value
        );
    }

    [Fact]
    public void ExpiredMetAndForeignCoordinatesCannotContributeEvenAfterHttpSuccess()
    {
        var slots = TimeAligner.CreateGrid(Location, [], Now).Slots;
        var om = Result(WeatherProviderId.OpenMeteo, slots.Select(t => Point(t)).ToArray());
        var met = Result(WeatherProviderId.MetNorway, [Point(Now)]);
        met = met with
        {
            Forecast = met.Forecast! with
            {
                Source = met.Forecast.Source with
                {
                    HttpExpiresAtUtc = Now
                }
            },
        };
        var wrong = Result(WeatherProviderId.WeatherApi, [Point(Now)], "Asia/Kolkata");
        wrong = wrong with
        {
            Forecast = wrong.Forecast! with
            {
                RequestedCoordinates = new(0, 0)
            }
        };
        var packet = Calculator.Calculate(Location, [met, wrong, om], Now, Now);
        Assert.Equal(1, packet.Points[0].Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(
            "source_expired",
            packet.ProviderResults.Single(r => r.Provider == WeatherProviderId.MetNorway).ExclusionReason
        );
        Assert.Equal(
            "coordinate_mismatch",
            packet.ProviderResults.Single(r => r.Provider == WeatherProviderId.WeatherApi).ExclusionReason
        );
        Assert.Contains("provider_unavailable", packet.Warnings);
    }

    [Fact]
    public void OffGridFutureHoursAreNotNearestTimeVotesAndAliasesAreNotConflicts()
    {
        var unknown = Location with
        {
            Location = Location.Location with
            {
                TimeZoneId = null
            }
        };
        var om = Result(WeatherProviderId.OpenMeteo, [Point(Now.AddHours(1))], "UTC");
        var api = Result(WeatherProviderId.WeatherApi, [Point(Now.AddHours(2))], "GMT");
        var packet = Calculator.Calculate(unknown, [api, om], Now, Now);
        Assert.False(packet.Range.Zone.HasConflict);
        Assert.All(packet.Points, p => Assert.True(p.MissingTemperature));
        Assert.Equal(5, packet.Days.Count);
        Assert.Null(packet.Days[0].FirstAvailableAtUtc);
    }

    [Theory]
    [InlineData(WeatherMetric.FeelsLike, 1.23456789, 3.23456789)]
    [InlineData(WeatherMetric.WindSpeed, 1.23456789, 3.23456789)]
    [InlineData(WeatherMetric.Humidity, 1.23456789, 3.23456789)]
    [InlineData(WeatherMetric.CloudCover, 1.23456789, 3.23456789)]
    [InlineData(WeatherMetric.SeaLevelPressure, 1000.23456789, 1002.23456789)]
    [InlineData(WeatherMetric.Visibility, 12000.23456789, 12002.23456789)]
    public void EachScalarUsesTheSameUnroundedMedian(WeatherMetric metric, double a, double b)
    {
        var value = Calculator.CalculateMetric(
            metric,
            [
                new(WeatherProviderId.OpenMeteo, a, MetricQuality.Available),
                new(WeatherProviderId.OpenWeather, b, MetricQuality.Available),
            ]
        );
        Assert.Equal(a / 2 + b / 2, value.Value);
        Assert.Equal(a, value.Min);
        Assert.Equal(b, value.Max);
    }

    [Fact]
    public void PairMedianDoesNotRoundSubnormalValidWindToZero()
    {
        var result = Calculator.CalculateMetric(
            WeatherMetric.WindSpeed,
            [
                new(WeatherProviderId.OpenMeteo, double.Epsilon, MetricQuality.Available),
                new(WeatherProviderId.OpenWeather, double.Epsilon, MetricQuality.Available),
            ]
        );
        Assert.Equal(double.Epsilon, result.Value);
    }

    internal static Dictionary<WeatherMetric, MetricQuality> Quality(
        WeatherMetric? m = null,
        MetricQuality q = MetricQuality.Available,
        WeatherMetric? second = null,
        MetricQuality secondQuality = MetricQuality.Available
    )
    {
        var all = Enum.GetValues<WeatherMetric>().ToDictionary(x => x, _ => MetricQuality.Available);
        if (m.HasValue)
            all[m.Value] = q;
        if (second.HasValue)
            all[second.Value] = secondQuality;
        return all;
    }

    internal static NormalizedForecastPoint Point(DateTimeOffset t, double? temperature = 10) =>
        new(t, temperature, 9, 5, 50, 30, 1000, 12000, WeatherCondition.Clear, true, "fixture", Quality());

    internal static ProviderResult Result(
        WeatherProviderId id,
        IReadOnlyList<NormalizedForecastPoint> points,
        string? zone = null
    ) =>
        new(
            id,
            ProviderStatus.Success,
            ProviderFailure.None,
            new(
                id,
                Location.Location.Coordinates,
                null,
                zone,
                new(Now, Now, null, null, null, WeatherTransport.Download, 200),
                new(
                    Enum.GetValues<WeatherMetric>().ToHashSet(),
                    false,
                    true,
                    5,
                    "fixture",
                    "fixture",
                    "https://example.invalid/"
                ),
                points,
                [],
                new Dictionary<string, int>()
            ),
            200
        );
}
