using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static MeteoAgregat.UnitTests.ForecastAggregationTests;

namespace MeteoAgregat.UnitTests;

public sealed class ModelSolarTests
{
    private static readonly MeteoAgregat.Core.Locations.LocationRef Place = ForecastAggregationTests.Location;
    private static readonly WeatherNormalizer Norm = new(new());

    private static ConsensusCalculator Math => new(Norm, new(Norm));

    [Theory]
    [InlineData("both")]
    [InlineData("temperature_missing")]
    [InlineData("wind_missing")]
    [InlineData("pressure_incompatible")]
    [InlineData("duplicate")]
    [InlineData("conflict")]
    public void PastMetricsUseIndependentExactSources(string scenario)
    {
        var at = Now.AddHours(-3);
        var om = Point(at, 8) with
        {
            Precipitation = new(
                WeatherProviderId.OpenMeteo,
                PrecipitationEvent.AnyPrecipitation,
                20,
                MetricQuality.Available,
                at.AddHours(-1),
                at
            ),
        };
        var wa = Point(at, 12) with
        {
            Precipitation = new(
                WeatherProviderId.WeatherApi,
                PrecipitationEvent.Rain,
                80,
                MetricQuality.Available,
                at,
                at.AddHours(1)
            ),
        };
        if (scenario == "temperature_missing")
            wa = wa with
            {
                TemperatureC = null,
                Quality = Quality(WeatherMetric.Temperature, MetricQuality.Missing)
            };
        if (scenario == "wind_missing")
            wa = wa with
            {
                WindSpeedMs = null,
                Quality = Quality(WeatherMetric.WindSpeed, MetricQuality.Missing)
            };
        if (scenario == "pressure_incompatible")
            wa = wa with
            {
                Quality = Quality(WeatherMetric.SeaLevelPressure, MetricQuality.Incompatible)
            };
        var points = new List<NormalizedForecastPoint> { om };
        if (scenario is "duplicate" or "conflict")
            points.Add(scenario == "duplicate" ? om : om with
            {
                TemperatureC = 60
            });
        points.Add(Point(Now));
        var packet = Math.Calculate(
            Place,
            [
                Result(WeatherProviderId.OpenMeteo, points.ToArray()),
                Result(WeatherProviderId.WeatherApi, [wa, Point(Now, 12)]),
            ],
            Now,
            Now
        );
        var past = packet.TodayModel.First();
        var count = scenario is "temperature_missing" or "duplicate" or "conflict" ? 1 : 2;
        Assert.Equal(count, past.Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.Equal(
            scenario == "temperature_missing" ? 8
                : count == 1 ? 12
                : 10,
            past.TemperatureC
        );
        Assert.Equal(
            scenario is "wind_missing" or "duplicate" or "conflict" ? 1 : 2,
            past.Metrics[WeatherMetric.WindSpeed].SourceCount
        );
        Assert.Equal(
            scenario is "pressure_incompatible" or "duplicate" or "conflict" ? 1 : 2,
            past.Metrics[WeatherMetric.SeaLevelPressure].SourceCount
        );
        Assert.Equal(scenario is "duplicate" or "conflict" ? 80 : 20, past.Precipitation!.Percent);
        Assert.Equal(2, packet.Points[0].Metrics[WeatherMetric.Temperature].SourceCount);
        Assert.NotNull(past.ConditionProvenance);
    }

    private static SolarDay Day(
        DateOnly date,
        WeatherProviderId provider = WeatherProviderId.OpenMeteo,
        string zone = "Europe/Kyiv"
    )
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        DateTimeOffset At(int hour)
        {
            var t = date.ToDateTime(new(hour, 0));
            return new DateTimeOffset(t, tz.GetUtcOffset(t)).ToUniversalTime();
        }

        return new(date, At(7), At(16), provider, Place.Location.Coordinates, zone);
    }

    [Theory]
    [InlineData("primary")]
    [InlineData("fallback")]
    [InlineData("wrong_zone")]
    [InlineData("wrong_coordinates")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    public void SolarSelectionIsDateAndLocationSpecific(string scenario)
    {
        var date = new DateOnly(2026, 11, 9);
        var omDays = Enumerable.Range(0, 5).Select(i => Day(date.AddDays(i))).ToArray();
        var waDays = omDays.Take(3).Select(d => d with { Provider = WeatherProviderId.WeatherApi }).ToArray();
        if (scenario == "fallback")
            omDays = omDays.Select(d => d with { SunriseAtUtc = null, SunsetAtUtc = null }).ToArray();
        if (scenario == "wrong_zone")
            waDays = waDays.Select(d => d with { TimeZoneId = "Etc/UTC" }).ToArray();
        if (scenario == "wrong_coordinates")
            waDays = waDays.Select(d => d with { Coordinates = new(1, 2) }).ToArray();
        if (scenario == "duplicate")
            omDays = [.. omDays, omDays[0]];
        if (scenario == "missing")
        {
            omDays = [];
            waDays = [];
        }

        var om = Result(WeatherProviderId.OpenMeteo, [Point(Now)]);
        var wa = Result(WeatherProviderId.WeatherApi, [Point(Now)]);
        var packet = Math.Calculate(
            Place,
            [
                om with
                {
                    Forecast = om.Forecast! with { SolarDays = omDays },
                },
                wa with
                {
                    Forecast = wa.Forecast! with { SolarDays = waDays },
                },
                ProviderResult.Fail(WeatherProviderId.OpenWeather, ProviderFailure.NotConfigured),
                ProviderResult.Fail(WeatherProviderId.MetNorway, ProviderFailure.NotConfigured),
            ],
            Now,
            Now
        );
        Assert.Equal(scenario == "missing" ? 0 : 5, packet.SolarDays.Count);
        if (packet.SolarDays.Count > 0)
            Assert.Equal(
                scenario is "fallback" or "duplicate" ? WeatherProviderId.WeatherApi : WeatherProviderId.OpenMeteo,
                packet.SolarDays[0].Provider
            );
        var row = new ForecastSnapshot();
        var key = ForecastCacheTests.Keys().Create(Place.Location.Coordinates, "Europe/Kyiv", Now);
        ForecastSqlCodec.Write(row, key, new(packet, Now.AddHours(1)));
        var restored = ForecastSqlCodec.Read(row)!;
        Assert.NotNull(restored);
        Assert.Equal(JsonSerializer.Serialize(packet.SolarDays), JsonSerializer.Serialize(restored.Packet.SolarDays));
        Assert.True(
            new ForecastCachePolicy(Options.Create(new ForecastCacheOptions())).IsValid(restored, key, Now)
        );
        if (packet.SolarDays.Count > 0)
        {
            var metadata = JsonNode.Parse(row.CoverageJson)!;
            metadata["SolarDays"]![0]!["SunriseAtUtc"] = Now.ToString("O");
            row.CoverageJson = metadata.ToJsonString();
            Assert.Null(ForecastSqlCodec.Read(row));
        }
    }

    [Theory]
    [InlineData("Europe/Kyiv", 2026, 11, 19)]
    [InlineData("America/New_York", 2026, 3, 8)]
    [InlineData("America/New_York", 2026, 11, 1)]
    [InlineData("Asia/Kathmandu", 2026, 11, 19)]
    public void OpenMeteoEpochSolarDatesRespectIanaZone(string zone, int year, int month, int day)
    {
        var date = new DateOnly(year, month, day);
        var solar = Enumerable.Range(0, 5).Select(i => Day(date.AddDays(i), zone: zone)).ToArray();
        var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
        var offset = (int)tz.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue)).TotalSeconds;
        var at = solar[0].SunriseAtUtc!.Value;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                latitude = 50.4546,
                longitude = 30.5238,
                timezone = zone,
                utc_offset_seconds = offset,
                hourly_units = new
                {
                    temperature_2m = "°C"
                },
                hourly = new
                {
                    time = new[] { at.ToUnixTimeSeconds() },
                    temperature_2m = new[] { 8 }
                },
                daily_units = new
                {
                    sunrise = "unixtime",
                    sunset = "unixtime"
                },
                daily = new
                {
                    time = solar.Select(s =>
                        new DateTimeOffset(s.LocalDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                            .AddSeconds(-offset)
                            .ToUnixTimeSeconds()
                    ),
                    sunrise = solar.Select(s => s.SunriseAtUtc!.Value.ToUnixTimeSeconds()),
                    sunset = solar.Select(s => s.SunsetAtUtc!.Value.ToUnixTimeSeconds()),
                },
            }
        );
        var result = new OpenMeteoMapper(Norm, new FakeTimeProvider(at), Options.Create(new WeatherHttpOptions())).Map(
            body,
            new(Place.Location.Coordinates),
            new(at, at, null, null, null, WeatherTransport.Download, 200)
        );
        Assert.Equal(solar, result.Forecast!.SolarDays);
    }

    [Theory]
    [InlineData("2026-11-19", "07:25 AM", "04:15 PM", "Europe/Kyiv", true)]
    [InlineData("2026-11-01", "01:30 AM", "04:15 PM", "America/New_York", false)]
    [InlineData("2026-03-08", "02:30 AM", "04:15 PM", "America/New_York", false)]
    [InlineData("2026-11-19", "No sunrise", "No sunset", "Europe/Kyiv", false)]
    public void WeatherApiSolarTextIsInvariantAndRejectsAmbiguousTimes(
        string date,
        string rise,
        string set,
        string zone,
        bool hasRise
    )
    {
        var at = DateTimeOffset.Parse(date + "T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                location = new
                {
                    lat = 50.4546,
                    lon = 30.5238,
                    tz_id = zone,
                },
                forecast = new
                {
                    forecastday = new[]
                    {
                        new
                        {
                            date,
                            astro = new { sunrise = rise, sunset = set },
                            hour = new[] { new { time_epoch = at.ToUnixTimeSeconds(), temp_c = 8 } },
                        },
                    },
                },
            }
        );
        var result = new WeatherApiMapper(
            Norm,
            new FakeTimeProvider(at),
            Options.Create(new WeatherHttpOptions()),
            Options.Create(new WeatherApiOptions())
        ).Map(body, new(Place.Location.Coordinates), new(at, at, null, null, null, WeatherTransport.Download, 200));
        var sun = Assert.Single(result.Forecast!.SolarDays);
        Assert.Equal(hasRise, sun.SunriseAtUtc.HasValue);
        Assert.True(sun.IsValid());
    }

    [Theory]
    [InlineData(2026, 11, 19, 7, 24, false)]
    [InlineData(2026, 11, 19, 7, 25, true)]
    [InlineData(2026, 11, 19, 16, 14, true)]
    [InlineData(2026, 11, 19, 16, 15, false)]
    [InlineData(2026, 11, 19, 17, 0, false)]
    [InlineData(2026, 7, 19, 17, 0, true)]
    public void ChosenCategoryKeepsItsOwnDayNightRepresentative(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        bool expectedDay
    )
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        var local = new DateTime(year, month, day, hour, minute, 0);
        var at = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        var rise = month == 7 ? new TimeOnly(5, 0) : new TimeOnly(7, 25);
        var set = month == 7 ? new TimeOnly(21, 0) : new TimeOnly(16, 15);
        var actualDay = TimeOnly.FromDateTime(local) >= rise && TimeOnly.FromDateTime(local) < set;
        var vote = new WeatherConditionVoting(Norm).Vote(
            [
                new(
                    WeatherProviderId.OpenMeteo,
                    WeatherCondition.Clear,
                    MetricQuality.Available,
                    8,
                    actualDay,
                    MetricQuality.Available
                ),
                new(
                    WeatherProviderId.WeatherApi,
                    WeatherCondition.Rain,
                    MetricQuality.Available,
                    12,
                    !actualDay,
                    MetricQuality.Available
                ),
            ],
            10
        );
        Assert.Equal(WeatherCondition.Clear, vote.Value);
        Assert.Equal(WeatherProviderId.OpenMeteo, vote.SelectedProvider);
        Assert.Equal(expectedDay, vote.IsDay);
        Assert.Equal(hour, TimeZoneInfo.ConvertTime(at, zone).Hour);
    }

    [Theory]
    [InlineData("value")]
    [InlineData("duplicate_source")]
    [InlineData("wrong_provider")]
    public void CorruptModelProvenanceCannotPassCachePolicy(string damage)
    {
        var packet = ForecastCacheTests.Packet();
        var model = packet.TodayModel[0];
        var metrics = model.Metrics.ToDictionary();
        var metric = metrics[WeatherMetric.Temperature];
        metrics[WeatherMetric.Temperature] = damage switch
        {
            "value" => metric with { Value = 999 },
            "duplicate_source" => metric with { Contributions = [.. metric.Contributions, metric.Contributions[0]] },
            _ => metric with
            {
                Contributions = [metric.Contributions[0] with { Provider = WeatherProviderId.MetNorway }],
            },
        };
        packet = packet with
        {
            TodayModel = [model with { Metrics = metrics }]
        };
        var key = ForecastCacheTests.Keys().Create(Place.Location.Coordinates, "Europe/Kyiv", Now);
        Assert.False(
            new ForecastCachePolicy(Options.Create(new ForecastCacheOptions())).IsValid(
                new(packet, Now.AddHours(1)),
                key,
                Now
            )
        );
    }

    [Fact]
    public void MalformedSolarOffsetDoesNotDiscardHourlyWeather()
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                latitude = 50.4546,
                longitude = 30.5238,
                timezone = "Europe/Kyiv",
                utc_offset_seconds = "invalid",
                hourly_units = new
                {
                    temperature_2m = "°C"
                },
                hourly = new
                {
                    time = new[] { Now.ToUnixTimeSeconds() },
                    temperature_2m = new[] { 8 }
                },
                daily_units = new
                {
                    sunrise = "unixtime",
                    sunset = "unixtime"
                },
                daily = new
                {
                    time = new[] { Now.ToUnixTimeSeconds() },
                    sunrise = new[] { Now.ToUnixTimeSeconds() },
                    sunset = new[] { Now.AddHours(4).ToUnixTimeSeconds() },
                },
            }
        );
        var result = new OpenMeteoMapper(Norm, new FakeTimeProvider(Now), Options.Create(new WeatherHttpOptions())).Map(
            body,
            new(Place.Location.Coordinates),
            new(Now, Now, null, null, null, WeatherTransport.Download, 200)
        );
        Assert.Equal(8, Assert.Single(result.Forecast!.Points).TemperatureC);
        Assert.Empty(result.Forecast.SolarDays);
    }

    [Fact]
    public void DuplicateUpstreamHourCannotSupplyPastModelMedian()
    {
        var at = Now.AddHours(-3);
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                latitude = 50.4546,
                longitude = 30.5238,
                timezone = "Europe/Kyiv",
                hourly_units = new
                {
                    temperature_2m = "°C"
                },
                hourly = new
                {
                    time = new[] { at.ToUnixTimeSeconds(), at.ToUnixTimeSeconds(), Now.ToUnixTimeSeconds() },
                    temperature_2m = new[] { 8, 60, 10 },
                },
            }
        );
        var om = new OpenMeteoMapper(Norm, new FakeTimeProvider(Now), Options.Create(new WeatherHttpOptions())).Map(
            body,
            new(Place.Location.Coordinates),
            new(Now, Now, null, null, null, WeatherTransport.Download, 200)
        );
        Assert.Equal(at, Assert.Single(om.Forecast!.DuplicateTimes));
        var packet = Math.Calculate(
            Place,
            [om, Result(WeatherProviderId.WeatherApi, [Point(at, 12), Point(Now, 12)])],
            Now,
            Now
        );
        var past = packet.TodayModel.First();
        Assert.Equal(12, past.TemperatureC);
        Assert.Equal(WeatherProviderId.WeatherApi, Assert.Single(past.Metrics[WeatherMetric.Temperature].SourceIds));
        Assert.Equal(11, packet.Points[0].Metrics[WeatherMetric.Temperature].Value);
    }
}
