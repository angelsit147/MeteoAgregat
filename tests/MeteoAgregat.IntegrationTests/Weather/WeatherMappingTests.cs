using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class WeatherMappingTests
{
    [Fact]
    public async Task InvalidOrMissingScalarDoesNotLoseOtherMetricsOrShiftShortArrays()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.OpenMeteo(), n =>
        {
            n["hourly"]!["temperature_2m"]![0] = "NaN";
            n["hourly"]!["apparent_temperature"] = new JsonArray(0);
            n["hourly"]!["relative_humidity_2m"]![0] = 101;
            n["hourly"]!["visibility"]![0] = -1;
            n["hourly_units"]!["pressure_msl"] = "surface-value-not-hPa";
        });
        var result = await Map(WeatherProviderId.OpenMeteo, body);
        Assert.Equal(ProviderStatus.Partial, result.Status);
        var points = result.Forecast!.Points;
        Assert.Equal(2, points.Count);
        Assert.Null(points[0].TemperatureC);
        Assert.Equal(MetricQuality.Invalid, points[0].Quality[WeatherMetric.Temperature]);
        Assert.Null(points[0].HumidityPct);
        Assert.Null(points[0].VisibilityM);
        Assert.Equal(0, points[0].WindSpeedMs);
        Assert.Equal(0, points[0].FeelsLikeC);
        Assert.Null(points[1].FeelsLikeC);
        Assert.Equal(MetricQuality.Missing, points[1].Quality[WeatherMetric.FeelsLike]);
        Assert.Equal(5.25, points[1].TemperatureC);
        Assert.Null(points[0].SeaLevelPressureHpa);
        Assert.Equal(MetricQuality.UnknownUnit, points[0].Quality[WeatherMetric.SeaLevelPressure]);
    }

    [Fact]
    public async Task DuplicateAndMissingHourlyTimesDoNotCreateAdditionalVotesOrInventHours()
    {
        var t = WeatherFixtures.Now.ToUnixTimeSeconds();
        var body = WeatherFixtures.Edit(WeatherFixtures.OpenMeteo([t, t, t + 7200]), n =>
            n["hourly"]!["temperature_2m"]![1] = 66
        );
        var result = await Map(WeatherProviderId.OpenMeteo, body);
        Assert.Equal(2, result.Forecast!.Points.Count);
        Assert.Equal(5.25, result.Forecast.Points[0].TemperatureC);
        Assert.Equal(1, result.Forecast.Warnings["duplicate_timestamp"]);
        Assert.DoesNotContain(result.Forecast.Points, p => p.ValidAtUtc == WeatherFixtures.Now.AddHours(1));
    }

    [Fact]
    public async Task OpenWeatherPressureIsSeaLevelAndVisibilityCappingIsNotAnExactMeasurement()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.OpenWeather(), n =>
        {
            ((JsonObject)n["list"]![0]!["main"]!).Remove("sea_level");
            ((JsonObject)n["list"]![1]!["main"]!).Remove("sea_level");
            ((JsonObject)n["list"]![1]!["main"]!).Remove("pressure");
            n["list"]![1]!["visibility"] = 9999;
            n["list"]![2]!["visibility"] = 10001;
            n["list"]![2]!["main"]!["sea_level"] = 1000;
            n["list"]![2]!["main"]!["pressure"] = 1010;
            ((JsonObject)n["list"]![2]!["wind"]!).Remove("speed");
        });
        var result = await Map(WeatherProviderId.OpenWeather, body);
        var points = result.Forecast!.Points;
        Assert.Equal(1013.25, points[0].SeaLevelPressureHpa);
        Assert.Equal("main.pressure", points[0].PressureSource);
        Assert.Null(points[1].SeaLevelPressureHpa);
        Assert.Equal(1000, points[2].SeaLevelPressureHpa);
        Assert.Equal("main.sea_level", points[2].PressureSource);
        Assert.Null(points[2].WindSpeedMs);
        Assert.Equal(MetricQuality.LowerBound, points[0].Quality[WeatherMetric.Visibility]);
        Assert.Equal(MetricQuality.Available, points[1].Quality[WeatherMetric.Visibility]);
        Assert.Null(points[2].VisibilityM);
        Assert.Equal(MetricQuality.Invalid, points[2].Quality[WeatherMetric.Visibility]);
        Assert.Equal(TimeSpan.FromHours(3), points[1].ValidAtUtc - points[0].ValidAtUtc);
        Assert.Null(result.Forecast.TimeZoneId);
    }

    [Theory]
    [InlineData(-1, MetricQuality.Available)]
    [InlineData(0, MetricQuality.LowerBound)]
    [InlineData(1, MetricQuality.Invalid)]
    public async Task VisibilityCapDistinguishesAdjacentRepresentableNumbers(int direction, MetricQuality expected)
    {
        var value = direction switch
        {
            -1 => Math.BitDecrement(10000d),
            1 => Math.BitIncrement(10000d),
            _ => 10000d,
        };
        var body = WeatherFixtures.Edit(WeatherFixtures.OpenWeather(), n => n["list"]![0]!["visibility"] = value);
        var result = await Map(WeatherProviderId.OpenWeather, body);
        var point = result.Forecast!.Points[0];
        Assert.Equal(expected, point.Quality[WeatherMetric.Visibility]);
        Assert.Equal(expected == MetricQuality.Invalid ? null : (double?)value, point.VisibilityM);
    }

    [Fact]
    public async Task MetNaturalTransitionAndPeriodConditionAreNotConvertedToThreeHourPoints()
    {
        var result = await Map(WeatherProviderId.MetNorway, WeatherFixtures.MetNorway());
        var forecast = result.Forecast!;
        Assert.Equal(
            new[] { 0, 1, 2, 8, 14 },
            forecast.Points.Select(p => (int)(p.ValidAtUtc - WeatherFixtures.Now).TotalHours)
        );
        Assert.Equal(2, forecast.Periods.Count(p => p.EndAtUtc - p.StartAtUtc == TimeSpan.FromHours(1)));
        Assert.Equal(3, forecast.Periods.Count(p => p.EndAtUtc - p.StartAtUtc == TimeSpan.FromHours(6)));
        Assert.All(forecast.Points, p =>
        {
            Assert.Null(p.Condition);
            Assert.Null(p.IsDay);
        });
        Assert.Contains(forecast.Periods, p =>
            p.StartAtUtc == WeatherFixtures.Now.AddHours(2) && p.Condition == WeatherCondition.Rain
        );
        Assert.Equal(WeatherFixtures.Now.AddHours(-1), forecast.Source.ProviderIssuedAtUtc);
    }

    [Fact]
    public async Task MetMalformedMetricPeriodAndUnknownCodePreserveRemainingWeather()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.MetNorway(), n =>
        {
            n["properties"]!["timeseries"]![0]!["data"]!["instant"]!["details"]!["air_temperature"] = "broken";
            n["properties"]!["timeseries"]![0]!["data"]!["instant"]!["details"]!["cloud_area_fraction"] = 0.5;
            n["properties"]!["timeseries"]![0]!["data"]!["next_1_hours"]!["summary"]!["symbol_code"] =
                "sensitive-unrecognized-code";
            n["properties"]!["timeseries"]![0]!["data"]!["next_hours"] = new JsonObject();
        });
        var result = await Map(WeatherProviderId.MetNorway, body);
        Assert.True(result.IsSuccess);
        Assert.Equal(ProviderStatus.Partial, result.Status);
        Assert.Null(result.Forecast!.Points[0].TemperatureC);
        Assert.Equal(0.5, result.Forecast.Points[0].CloudCoverPct);
        Assert.Equal(60, result.Forecast.Points[0].HumidityPct);
        Assert.Null(result.Forecast.Periods[0].ProviderConditionCode);
        Assert.Equal(MetricQuality.Invalid, result.Forecast.Periods[0].Quality);
        Assert.Contains("invalid_period", result.Forecast.Warnings.Keys);
    }

    [Fact]
    public async Task EpochTimesAreUtcEvenWithHalfHourZoneAndDstOverlap()
    {
        var india = WeatherFixtures.Edit(WeatherFixtures.OpenMeteo(), n =>
        {
            n["timezone"] = "Asia/Kolkata";
            n["utc_offset_seconds"] = 19800;
        });
        var indian = await Map(WeatherProviderId.OpenMeteo, india);
        Assert.Equal(WeatherFixtures.Now, indian.Forecast!.Points[0].ValidAtUtc);
        Assert.Equal("Asia/Kolkata", indian.Forecast.TimeZoneId);
        Assert.Equal(
            TimeSpan.FromMinutes(330),
            TimeZoneInfo
                .ConvertTime(
                    indian.Forecast.Points[0].ValidAtUtc,
                    TimeZoneInfo.FindSystemTimeZoneById(indian.Forecast.TimeZoneId!)
                )
                .Offset
        );
        var first = DateTimeOffset.Parse("2026-10-25T00:30:00Z");
        var second = first.AddHours(1);
        var overlap = WeatherFixtures.OpenMeteo([first.ToUnixTimeSeconds(), second.ToUnixTimeSeconds()]);
        var result = await Map(WeatherProviderId.OpenMeteo, overlap, new FakeTimeProvider(second));
        Assert.Equal(2, result.Forecast!.Points.Count);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        var a = TimeZoneInfo.ConvertTime(result.Forecast.Points[0].ValidAtUtc, zone);
        var b = TimeZoneInfo.ConvertTime(result.Forecast.Points[1].ValidAtUtc, zone);
        Assert.Equal(a.DateTime, b.DateTime);
        Assert.NotEqual(a.Offset, b.Offset);
    }

    [Fact]
    public async Task IsoOffsetsAreConvertedWhileOffsetlessAndUnboundedTimesAreRejectedIndividually()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.MetNorway(), n =>
        {
            n["properties"]!["timeseries"]![0]!["time"] = "2026-11-08T14:00:00+02:00";
            n["properties"]!["timeseries"]![1]!["time"] = "2026-11-08T13:00:00";
            n["properties"]!["timeseries"]![2]!["time"] = "2200-01-01T00:00:00Z";
        });
        var result = await Map(WeatherProviderId.MetNorway, body);
        Assert.Equal(3, result.Forecast!.Points.Count);
        Assert.Equal(WeatherFixtures.Now, result.Forecast.Points[0].ValidAtUtc);
        Assert.Contains("invalid_timestamp", result.Forecast.Warnings.Keys);
        Assert.Contains("timestamp_out_of_range", result.Forecast.Warnings.Keys);
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo)]
    [InlineData(WeatherProviderId.OpenWeather)]
    [InlineData(WeatherProviderId.MetNorway)]
    public async Task UnexpectedStructureOrWrongLocationCannotBecomeSuccess(WeatherProviderId id)
    {
        Assert.Equal(ProviderFailure.InvalidPayload, (await Map(id, "{}"u8.ToArray())).Failure);
        var wrong = WeatherFixtures.Edit(WeatherFixtures.For(id), n =>
        {
            if (id == WeatherProviderId.OpenMeteo)
                n["latitude"] = -50;
            else if (id == WeatherProviderId.OpenWeather)
                n["city"]!["coord"]!["lat"] = -50;
            else
                n["geometry"]!["coordinates"]![1] = -50;
        });
        Assert.Equal(ProviderFailure.InvalidPayload, (await Map(id, wrong)).Failure);
    }

    [Fact]
    public async Task ValidUtcAliasesArePreservedAndDayFlagAloneIsNotWeatherData()
    {
        foreach (var id in new[] { "UTC", "GMT", "Etc/UTC" })
        {
            var body = WeatherFixtures.Edit(WeatherFixtures.OpenMeteo(), n => n["timezone"] = id);
            Assert.Equal(id, (await Map(WeatherProviderId.OpenMeteo, body)).Forecast!.TimeZoneId);
        }

        var empty = WeatherFixtures.Edit(WeatherFixtures.OpenMeteo(), n =>
        {
            foreach (
                var field in ((JsonObject)n["hourly"]!)
                    .Select(p => p.Key)
                    .Where(k => k is not ("time" or "is_day"))
                    .ToArray()
            )
                ((JsonObject)n["hourly"]!).Remove(field);
        });
        Assert.Equal(ProviderFailure.NoUsableData, (await Map(WeatherProviderId.OpenMeteo, empty)).Failure);
    }

    [Fact]
    public async Task MissingTemperatureIsNotZeroAndDoesNotDiscardOtherUsefulMetrics()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.OpenWeather(), n =>
        {
            foreach (var row in (JsonArray)n["list"]!)
                row!["main"]!["temp"] = null;
        });
        var result = await Map(WeatherProviderId.OpenWeather, body);
        Assert.True(result.IsSuccess);
        Assert.Equal(ProviderStatus.Partial, result.Status);
        Assert.All(result.Forecast!.Points, p =>
        {
            Assert.Null(p.TemperatureC);
            Assert.Equal(0, p.WindSpeedMs);
        });
    }

    private static async Task<ProviderResult> Map(WeatherProviderId id, byte[] body, FakeTimeProvider? clock = null)
    {
        var time = clock ?? new FakeTimeProvider(WeatherFixtures.Now);
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(body, time.GetUtcNow())),
            time
        );
        return await host.Provider(id).GetForecastAsync(WeatherHarness.Request, default);
    }
}
