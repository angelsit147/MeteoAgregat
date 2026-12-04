using System.Text;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static MeteoAgregat.UnitTests.ForecastAggregationTests;

namespace MeteoAgregat.UnitTests;

public sealed class ForecastPresentationTests
{
    private static readonly MeteoAgregat.Core.Locations.LocationRef Kyiv = ForecastAggregationTests.Location;
    private readonly WeatherNormalizer normalizer = new(new());
    private static readonly ForecastSourceMetadata Source = new(
        Now,
        Now,
        null,
        null,
        null,
        WeatherTransport.Download,
        200
    );
    private static readonly WeatherRequest Request = new(Kyiv.Location.Coordinates);

    private ConsensusCalculator Calculator => new(normalizer, new(normalizer));

    [Theory]
    [InlineData("0", "%", 0d, MetricQuality.Available)]
    [InlineData("100", "%", 100d, MetricQuality.Available)]
    [InlineData("-1", "%", null, MetricQuality.Invalid)]
    [InlineData("101", "%", null, MetricQuality.Invalid)]
    [InlineData("null", "%", null, MetricQuality.Missing)]
    [InlineData("50", "mm", null, MetricQuality.UnknownUnit)]
    public void OpenMeteoProbabilityUsesPercentAndPrecedingHour(
        string raw,
        string unit,
        double? expected,
        MetricQuality quality
    )
    {
        var body = $$$"""
            {"latitude":50.4546,"longitude":30.5238,"timezone":"Europe/Kyiv",
             "hourly_units":{"temperature_2m":"°C","precipitation_probability":"{{{unit}}}"},
             "hourly":{"time":[{{{Now.ToUnixTimeSeconds()}}}],"temperature_2m":[8],"precipitation_probability":[{{{raw}}}]}}
            """;
        var mapped = new OpenMeteoMapper(
            normalizer,
            new FakeTimeProvider(Now),
            Options.Create(new WeatherHttpOptions())
        ).Map(Encoding.UTF8.GetBytes(body), Request, Source);
        var chance = Assert.Single(mapped.Forecast!.Points).Precipitation!;
        Assert.Equal(
            new(
                WeatherProviderId.OpenMeteo,
                PrecipitationEvent.AnyPrecipitation,
                expected,
                quality,
                Now.AddHours(-1),
                Now
            ),
            chance
        );
    }

    [Fact]
    public void FractionAndRainHaveDifferentSemanticsAndOnlyDocumentedHourIsSelected()
    {
        var openWeather = $$$"""
            {"cod":"200","city":{"coord":{"lat":50.4546,"lon":30.5238}},
             "list":[{"dt":{{{Now.ToUnixTimeSeconds()}}},"main":{"temp":8},"pop":0.37}]}
            """;
        var weatherApi = $$$"""
            {"location":{"lat":50.4546,"lon":30.5238,"tz_id":"Europe/Kyiv"},
             "forecast":{"forecastday":[{"date":"2026-11-09","hour":[{"time_epoch":{{{Now.ToUnixTimeSeconds()}}},"temp_c":8,"chance_of_rain":61}]}]}}
            """;
        var limits = Options.Create(new WeatherHttpOptions());
        var ow = new OpenWeatherMapper(normalizer, new FakeTimeProvider(Now), limits).Map(
            Encoding.UTF8.GetBytes(openWeather),
            Request,
            Source
        );
        var wa = new WeatherApiMapper(
            normalizer,
            new FakeTimeProvider(Now),
            limits,
            Options.Create(new WeatherApiOptions())
        ).Map(Encoding.UTF8.GetBytes(weatherApi), Request, Source);
        var chance = Assert.Single(ow.Forecast!.Points).Precipitation!;
        Assert.Equal(
            new(
                WeatherProviderId.OpenWeather,
                PrecipitationEvent.AnyPrecipitation,
                37,
                MetricQuality.Available,
                null,
                null
            ),
            chance
        );
        Assert.Null(Calculator.Calculate(Kyiv, [ow], Now, Now).Points[0].Precipitation);
        Assert.Equal(
            new(
                WeatherProviderId.WeatherApi,
                PrecipitationEvent.Rain,
                61,
                MetricQuality.Available,
                Now,
                Now.AddHours(1)
            ),
            Calculator.Calculate(Kyiv, [ow, wa], Now, Now).Points[0].Precipitation
        );
    }

    [Fact]
    public void OpenMeteoWinsWithoutAveragingAndBothAdditionsSurviveCache()
    {
        var omChance = new PrecipitationChance(
            WeatherProviderId.OpenMeteo,
            PrecipitationEvent.AnyPrecipitation,
            0,
            MetricQuality.Available,
            Now,
            Now.AddHours(1)
        );
        var rain = new PrecipitationChance(
            WeatherProviderId.WeatherApi,
            PrecipitationEvent.Rain,
            90,
            MetricQuality.Available,
            Now,
            Now.AddHours(1)
        );
        var om = Result(
            WeatherProviderId.OpenMeteo,
            [
                Point(Now.AddHours(-1), 2),
                Point(Now),
                Point(Now.AddHours(1)) with
                {
                    Precipitation = omChance,
                },
                Point(Now.AddHours(3)),
            ]
        );
        var wa = Result(WeatherProviderId.WeatherApi, [Point(Now) with { Precipitation = rain }]);
        var packet = Calculator.Calculate(
            Kyiv,
            [
                om,
                wa,
                ProviderResult.Fail(WeatherProviderId.MetNorway, ProviderFailure.NotConfigured),
                ProviderResult.Fail(WeatherProviderId.OpenWeather, ProviderFailure.NotConfigured),
            ],
            Now,
            Now
        );
        Assert.Equal(omChance, packet.Points[0].Precipitation);
        Assert.Equal(2, packet.Points[0].Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(2, packet.TodayModel[0].TemperatureC);
        var key = ForecastCacheTests.Keys().Create(Kyiv.Location.Coordinates, "Europe/Kyiv", Now);
        var row = new ForecastSnapshot();
        ForecastSqlCodec.Write(row, key, new(packet, Now.AddHours(1)));
        var restored = ForecastSqlCodec.Read(row)!;
        var policy = new ForecastCachePolicy(Options.Create(new ForecastCacheOptions()));
        Assert.True(policy.IsValid(restored, key, Now));
        Assert.Equal(omChance, restored.Packet.Points[0].Precipitation);
        var later = ForecastCachePolicy.Project(restored, Kyiv, Now.AddMinutes(15))!;
        Assert.DoesNotContain(later.Points, p => p.ValidAtUtc == Now);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(packet.TodayModel),
            System.Text.Json.JsonSerializer.Serialize(later.TodayModel)
        );
        row.AlgorithmVersion = "median-utc3h-v2";
        Assert.Null(ForecastSqlCodec.Read(row));
    }

    [Theory]
    [InlineData(3, 8, 23)]
    [InlineData(11, 1, 25)]
    public void LocalDayModelKeepsActualDstHoursAndExcludesAdjacentDates(int month, int day, int count)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DateTimeOffset Midnight(int d) =>
            new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, month, d), zone), TimeSpan.Zero);
        var start = Midnight(day);
        var reference = start.AddHours(10);
        var location = Kyiv with
        {
            Location = Kyiv.Location with
            {
                TimeZoneId = zone.Id
            }
        };
        var result = Result(
            WeatherProviderId.OpenMeteo,
            Enumerable.Range(-1, count + 2).Select(h => Point(start.AddHours(h))).ToArray()
        );
        result = result with
        {
            Forecast = result.Forecast! with
            {
                Source = Source with
                {
                    DownloadedAtUtc = reference,
                    ValidatedAtUtc = reference
                },
            },
        };
        var packet = Calculator.Calculate(location, [result], reference, reference);
        Assert.Equal(count, packet.TodayModel.Count);
        Assert.Equal(Midnight(day + 1).AddHours(-1), packet.TodayModel[^1].ValidAtUtc);
        Assert.Equal(count == 25 ? 2 : 1, packet.TodayModel.Count(p => p.LocalTimeWithOffset.Hour == 1));
        Assert.All(packet.Points, p => Assert.True(p.ValidAtUtc >= reference));
        Assert.Equal(5, packet.Days.Count);
    }

    [Theory]
    [InlineData("America/New_York", 2026, 3, 8, 8)]
    [InlineData("America/New_York", 2026, 11, 1, 8)]
    [InlineData("Asia/Kathmandu", 2026, 11, 13, 8)]
    public void LocalDayGridKeepsUtcCadenceAndLocalOffsets(string zoneId, int year, int month, int day, int count)
    {
        var date = new DateOnly(year, month, day);
        var slots = TimeAligner.LocalDaySlots(date, TimeZoneInfo.FindSystemTimeZoneById(zoneId));
        Assert.Equal(count, slots.Length);
        Assert.All(slots, slot =>
        {
            Assert.Equal(date, DateOnly.FromDateTime(slot.DateTime));
            Assert.Equal(0, slot.UtcDateTime.Hour % 3);
        });
        Assert.All(slots.Zip(slots.Skip(1)), pair => Assert.Equal(TimeSpan.FromHours(3), pair.Second - pair.First));
        if (zoneId == "Asia/Kathmandu")
            Assert.All(slots, slot => Assert.Equal(45, slot.Minute));
    }

    [Fact]
    public void ThreeHourOffsetRollbackKeepsBothInstancesOfTheSameClockTime()
    {
        var hour = new DateTime(1, 1, 1, 3, 0, 0);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1),
            new DateTime(2020, 12, 31),
            TimeSpan.FromHours(3),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(hour, 10, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(hour, 3, 8)
        );
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Test offset rollback",
            TimeSpan.FromHours(8),
            "Test",
            "Standard",
            "Summer",
            [rule]
        );
        var slots = TimeAligner.LocalDaySlots(new DateOnly(2020, 3, 8), zone);
        Assert.Equal(9, slots.Length);
        var repeated = Assert.Single(slots.GroupBy(slot => slot.TimeOfDay), group => group.Count() == 2).ToArray();
        Assert.Equal(TimeSpan.FromHours(11), repeated[0].Offset);
        Assert.Equal(TimeSpan.FromHours(8), repeated[1].Offset);
        Assert.Equal(TimeSpan.FromHours(3), repeated[1] - repeated[0]);
    }

    [Fact]
    public void ModelFallbackKeepsSingleSourceAndRejectsIncompatiblePressureAndProbabilities()
    {
        var at = Now.AddHours(-3);
        var validRain = new PrecipitationChance(
            WeatherProviderId.WeatherApi,
            PrecipitationEvent.Rain,
            32,
            MetricQuality.Available,
            at,
            at.AddHours(1)
        );
        var wa = Result(
            WeatherProviderId.WeatherApi,
            [
                Point(at, 7) with
                {
                    Quality = Quality(WeatherMetric.SeaLevelPressure, MetricQuality.Incompatible),
                    Precipitation = validRain,
                },
                Point(Now) with
                {
                    Precipitation = validRain,
                },
            ]
        );
        var om = Result(WeatherProviderId.OpenMeteo, [Point(at, null), Point(Now, 11)]);
        var packet = Calculator.Calculate(Kyiv, [om, wa], Now, Now);
        var past = packet.TodayModel.First();
        Assert.Null(past.Provider);
        Assert.Equal(WeatherProviderId.WeatherApi, Assert.Single(past.Metrics[WeatherMetric.Temperature].SourceIds));
        Assert.Equal(7, past.TemperatureC);
        Assert.Equal(5, past.Metrics[WeatherMetric.WindSpeed].Value);
        Assert.Equal(1000, past.Metrics[WeatherMetric.SeaLevelPressure].Value);
        Assert.Single(past.Metrics[WeatherMetric.SeaLevelPressure].SourceIds);
        Assert.Contains(past.Metrics[WeatherMetric.SeaLevelPressure].Contributions, c =>
            c.Quality == MetricQuality.Incompatible
        );
        Assert.Equal(validRain, past.Precipitation);
        Assert.Null(packet.TodayModel.Last().Precipitation);
        Assert.Null(packet.TodayModel.Last().Provider);
        Assert.Equal(2, packet.TodayModel.Last().Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(2, packet.Points[0].Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(10.5, packet.Points[0].Metrics[WeatherMetric.Temperature].Value);
    }
}
