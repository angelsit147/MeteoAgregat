using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.UnitTests;

public sealed class ForecastCacheTests
{
    internal static readonly DateTimeOffset Now = ForecastAggregationTests.Now;
    internal static readonly LocationRef Location = ForecastAggregationTests.Location;

    internal static ForecastCacheKeyFactory Keys(ForecastCacheOptions? cache = null, WeatherApiOptions? api = null) =>
        new(
            Options.Create(cache ?? new()),
            Options.Create(new OpenMeteoOptions()),
            Options.Create(new OpenWeatherOptions()),
            Options.Create(new MetNorwayOptions { Enabled = false }),
            Options.Create(api ?? new()),
            Options.Create(new WeatherNormalizationOptions())
        );

    internal static ForecastPacket Packet(
        DateTimeOffset? at = null,
        string zone = "Europe/Kyiv",
        double value = 10,
        ProviderFailure? metFailure = null,
        TimeSpan? metLifetime = null
    )
    {
        var now = at ?? Now;
        var location = Location with
        {
            Location = Location.Location with
            {
                TimeZoneId = zone
            }
        };
        var norm = new WeatherNormalizer(new());
        var grid = TimeAligner.CreateGrid(location, [], now);
        var results = Enum.GetValues<WeatherProviderId>()
            .Select(id =>
            {
                if (id == WeatherProviderId.MetNorway && metFailure.HasValue)
                    return ProviderResult.Fail(id, metFailure.Value);
                var points = grid
                    .Slots.Select((t, i) => ForecastAggregationTests.Point(t, value + (int)id + i / 100d))
                    .ToArray();
                var result = ForecastAggregationTests.Result(id, points, zone);
                return result with
                {
                    Forecast = result.Forecast! with
                    {
                        Source = new(
                            now,
                            now,
                            now.AddHours(-1),
                            id == WeatherProviderId.MetNorway ? now + (metLifetime ?? TimeSpan.FromHours(5)) : null,
                            null,
                            id == WeatherProviderId.MetNorway ? WeatherTransport.SqlCache : WeatherTransport.Download,
                            200,
                            ResponseExpiresAtUtc: id == WeatherProviderId.MetNorway ? now.AddHours(5) : null,
                            NextAllowedRequestAtUtc: id == WeatherProviderId.MetNorway ? now.AddHours(3) : null
                        ),
                    },
                };
            })
            .ToArray();
        return new ConsensusCalculator(norm, new(norm)).Calculate(location, results, now, now);
    }

    private static ForecastCachePolicy Policy(int ttl = 60) =>
        new(Options.Create(new ForecastCacheOptions { TtlMinutes = ttl }));

    [Theory]
    [InlineData(3599, true)]
    [InlineData(3600, false)]
    [InlineData(3601, false)]
    public void AbsoluteTtlBoundary(int seconds, bool fresh)
    {
        var p = Packet();
        var policy = Policy();
        Assert.Equal(
            fresh,
            policy.IsValid(
                new(p, policy.Expiry(p)!.Value),
                Keys().Create(Location.Location.Coordinates, "Europe/Kyiv", Now),
                Now.AddSeconds(seconds)
            )
        );
    }

    [Theory]
    [InlineData(15)]
    [InlineData(60)]
    public void ConfiguredTtlStartsAtCollection(int minutes)
    {
        var p = Packet() with
        {
            CollectionStartedAtUtc = Now.AddSeconds(-10)
        };
        Assert.Equal(Now.AddSeconds(-10).AddMinutes(minutes), Policy(minutes).Expiry(p));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    [InlineData(-1)]
    public void InvalidTtlIsRejected(int ttl) => Assert.False(ForecastCacheOptions.IsValid(new() { TtlMinutes = ttl }));

    [Theory]
    [InlineData(20, 20)]
    [InlineData(300, 60)]
    public void EffectiveMetFreshnessCapsAggregateWithoutChangingCooldown(int freshMinutes, int expected)
    {
        var p = Packet(metLifetime: TimeSpan.FromMinutes(freshMinutes));
        Assert.Equal(Now.AddMinutes(expected), Policy().Expiry(p));
        Assert.Equal(
            Now.AddHours(3),
            p.ProviderResults.Single(x => x.Provider == WeatherProviderId.MetNorway).Source!.NextAllowedRequestAtUtc
        );
    }

    [Theory]
    [InlineData(ProviderFailure.RefreshDeferred)]
    [InlineData(ProviderFailure.CacheProtocolError)]
    [InlineData(ProviderFailure.CacheRecoveryRequired)]
    [InlineData(ProviderFailure.NoUsableData)]
    public void UnusedMetDoesNotShortenTtl(ProviderFailure failure) =>
        Assert.Equal(Now.AddHours(1), Policy().Expiry(Packet(metFailure: failure)));

    [Fact]
    public void SuccessfulMetWithoutAcceptedValuesDoesNotCapTtl()
    {
        var p = Packet(metFailure: ProviderFailure.RefreshDeferred);
        var results = p
            .ProviderResults.Select(x =>
                x.Provider == WeatherProviderId.MetNorway
                    ? x with
                    {
                        ForecastAvailable = true,
                        Source = new(Now, Now, null, Now.AddMinutes(1), null, WeatherTransport.SqlCache, 200),
                    }
                    : x
            )
            .ToArray();
        Assert.Equal(Now.AddHours(1), Policy().Expiry(p with
        {
            ProviderResults = results
        }));
    }

    [Theory]
    [InlineData("future_collection")]
    [InlineData("future_aggregation")]
    [InlineData("reversed_time")]
    [InlineData("oversized_ttl")]
    [InlineData("missing_slot")]
    [InlineData("wrong_zone")]
    [InlineData("wrong_date")]
    public void DamagedOrMismatchedPackageCannotHit(string damage)
    {
        var p = Packet();
        var expiry = Now.AddHours(1);
        p = damage switch
        {
            "future_collection" => p with { CollectionStartedAtUtc = Now.AddMinutes(1) },
            "future_aggregation" => p with { AggregatedAtUtc = Now.AddMinutes(1) },
            "reversed_time" => p with { AggregatedAtUtc = Now.AddMinutes(-1) },
            "missing_slot" => p with { Points = p.Points.Skip(1).ToArray() },
            "wrong_zone" => p with { Range = p.Range with { Zone = new("Etc/UTC", "location", false, false) } },
            "wrong_date" => p with { Range = p.Range with { LocalStartDate = p.Range.LocalStartDate.AddDays(1) } },
            _ => p,
        };
        if (damage == "oversized_ttl")
            expiry = Now.AddMinutes(61);
        Assert.False(
            Policy().IsValid(new(p, expiry), Keys().Create(Location.Location.Coordinates, "Europe/Kyiv", Now), Now)
        );
        var canonical = Packet();
        var nonUtc = canonical with
        {
            Points = canonical
                .Points.Select(
                    (x, i) => i == 0 ? x with { ValidAtUtc = x.ValidAtUtc.ToOffset(TimeSpan.FromHours(2)) } : x
                )
                .ToArray(),
        };
        Assert.False(
            Policy()
                .IsValid(
                    new(nonUtc, Now.AddHours(1)),
                    Keys().Create(Location.Location.Coordinates, "Europe/Kyiv", Now),
                    Now
                )
        );
    }

    [Theory]
    [InlineData(1.123456, 2.123456, 1.123499, 2.123499)]
    [InlineData(-1.123456, -2.123456, -1.123499, -2.123499)]
    [InlineData(0, 180, 0, -180)]
    [InlineData(-0.00001, -0.00001, 0, 0)]
    public void CanonicalDecimalCoordinatesShareKey(decimal lat, decimal lon, decimal otherLat, decimal otherLon) =>
        Assert.Equal(
            Keys().Create(new(lat, lon), "Europe/Kyiv", Now),
            Keys().Create(new(otherLat, otherLon), "Europe/Kyiv", Now)
        );

    [Fact]
    public void KeysDistinguishVersionsDateZoneCoordinatesAndProviderHorizon()
    {
        var keys = Keys();
        var coord = Location.Location.Coordinates;
        var baseline = keys.Create(coord, "Europe/Kyiv", Now);
        Assert.NotEqual(baseline.Value, keys.Create(new(50, 30), "Europe/Kyiv", Now).Value);
        Assert.NotEqual(baseline.Value, keys.Create(coord, "Etc/UTC", Now).Value);
        Assert.NotEqual(baseline.Value, keys.Create(coord, "Europe/Kyiv", Now.AddDays(1)).Value);
        Assert.NotEqual(baseline.Value, keys.Create(coord, "Europe/Kyiv", Now, "median-v2").Value);
        Assert.NotEqual(
            baseline.Value,
            Keys(new()
            {
                ProviderConfigRevision = "providers-v2"
            }).Create(coord, "Europe/Kyiv", Now).Value
        );
        Assert.NotEqual(baseline.Value, Keys(api: new()
        {
            ForecastDays = 5
        }).Create(coord, "Europe/Kyiv", Now).Value);
        Assert.InRange(baseline.Value.Length, 1, 400);
    }

    [Fact]
    public void KeyContainsNoSecretsAndIgnoresLocationIdentityAndUnits()
    {
        const string secret = "fixture-key-sensitive-value";
        var key = Keys(api: new()
        {
            ApiKey = secret
        }).Create(Location.Location.Coordinates, "Europe/Kyiv", Now);
        Assert.DoesNotContain(secret, key.Value);
        Assert.DoesNotContain(Location.LocationId.ToString(), key.Value);
        Assert.Equal(
            key,
            Keys(api: new()
            {
                ApiKey = "another-fixture-key"
            })
                .Create(Location.Location.Coordinates, "Europe/Kyiv", Now)
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid/timezone")]
    [InlineData("+02:00")]
    public void UnknownZoneUsesProvisionalCoordinateKey(string? zone)
    {
        var key = Keys().Create(Location.Location.Coordinates, zone, Now);
        Assert.Null(key.TimeZoneId);
        Assert.Null(key.LocalStartDate);
        Assert.Contains("provisional", key.Value);
        Assert.Equal(key, Keys().Create(Location.Location.Coordinates, null, Now.AddDays(1)));
    }

    [Theory]
    [InlineData("2026-03-29T00:50:00Z", "Europe/Kyiv", 20)]
    [InlineData("2026-10-25T00:50:00Z", "Europe/Kyiv", 20)]
    [InlineData("2026-11-09T23:50:00Z", "America/New_York", 20)]
    [InlineData("2026-11-09T04:50:00Z", "Asia/Kolkata", 20)]
    public void HitsAdaptDstUtcMidnightAndFractionalOffsetsWithoutChangingStoredValues(
        string start,
        string zone,
        int minutes
    )
    {
        var at = DateTimeOffset.Parse(start);
        var p = Packet(at, zone);
        var stored = new StoredForecast(p, at.AddHours(1));
        var hit = ForecastCachePolicy.Project(stored, p.Location, at.AddMinutes(minutes));
        Assert.NotNull(hit);
        Assert.Equal(at.AddMinutes(minutes), hit.Range.ReferenceAtUtc);
        Assert.All(hit.Points, x =>
        {
            Assert.True(x.ValidAtUtc >= hit.Range.ReferenceAtUtc);
            Assert.Equal(p.Points.Single(y => y.ValidAtUtc == x.ValidAtUtc), x);
        });
        Assert.Equal(p.CollectionStartedAtUtc, hit.CollectionStartedAtUtc);
        Assert.Equal(p.AggregatedAtUtc, hit.AggregatedAtUtc);
        Assert.Equal(5, hit.Days.Count);
    }

    [Theory]
    [InlineData("2026-11-09T21:50:00Z", "Europe/Kyiv")]
    [InlineData("2026-11-30T21:50:00Z", "Europe/Kyiv")]
    [InlineData("2026-12-31T21:50:00Z", "Europe/Kyiv")]
    public void LocalMidnightRejectsOldCalendarEvenInsideTtl(string start, string zone)
    {
        var at = DateTimeOffset.Parse(start);
        var p = Packet(at, zone);
        Assert.Null(ForecastCachePolicy.Project(new(p, at.AddHours(1)), p.Location, at.AddMinutes(20)));
    }

    [Fact]
    public void ThreeHourBoundaryPrunesAndRebuildsDailySummariesWithoutSlidingExpiry()
    {
        var at = Now.AddMinutes(-2);
        var p = Packet(at);
        var stored = new StoredForecast(p, at.AddHours(1));
        var hit = ForecastCachePolicy.Project(stored, p.Location, Now.AddMinutes(2))!;
        Assert.Equal(Now.AddHours(3), hit.Range.Slots[0]);
        Assert.Equal(p.Points.Count - 1, hit.Points.Count);
        Assert.Equal(p.Days[0].ExpectedPointCount - 1, hit.Days[0].ExpectedPointCount);
        Assert.Equal(hit.Points.First().Metrics[WeatherMetric.Temperature].Value, hit.Days[0].MinTemperatureC);
        Assert.Equal(at.AddHours(1), stored.ExpiresAtUtc);
        Assert.DoesNotContain(hit.Points, x => x.LocalDate >= hit.Range.LocalStartDate.AddDays(5));
    }

    [Fact]
    public void CodecRoundTripPreservesProvenanceAndAliasesKeepOwnIdentity()
    {
        var p = Packet();
        var keys = Keys();
        var key = keys.Create(Location.Location.Coordinates, "Europe/Kyiv", Now);
        var row = new ForecastSnapshot();
        ForecastSqlCodec.Write(row, key, new(p, Now.AddHours(1)));
        var restored = ForecastSqlCodec.Read(row)!;
        Assert.True(Policy().IsValid(restored, key, Now));
        var alias = Location with
        {
            LocationId = Guid.NewGuid(),
            Location = Location.Location with
            {
                Name = "Інша назва"
            },
        };
        var hit = ForecastCachePolicy.Project(restored, alias, Now)!;
        Assert.Equal(alias, hit.Location);
        Assert.Equal(p.ProviderResults[2].Source, hit.ProviderResults[2].Source);
        foreach (var point in p.Points)
            foreach (var metric in point.Metrics.Keys)
            {
                var actual = hit.Points.Single(x => x.ValidAtUtc == point.ValidAtUtc).Metrics[metric];
                var expected = point.Metrics[metric];
                Assert.Equal(expected.Value, actual.Value);
                Assert.Equal(expected.Min, actual.Min);
                Assert.Equal(expected.Max, actual.Max);
                Assert.Equal(expected.SourceIds, actual.SourceIds);
                Assert.Equal(expected.Contributions, actual.Contributions);
            }
    }

    [Theory]
    [InlineData("json")]
    [InlineData("version")]
    [InlineData("point")]
    [InlineData("scalar")]
    public void CodecRejectsPartialOrCorruptStorage(string corruption)
    {
        var p = Packet();
        var row = new ForecastSnapshot();
        ForecastSqlCodec.Write(
            row,
            Keys().Create(Location.Location.Coordinates, "Europe/Kyiv", Now),
            new(p, Now.AddHours(1))
        );
        if (corruption == "json")
            row.ProvenanceJson = "{}";
        if (corruption == "version")
            row.CoverageJson = row.CoverageJson.Replace("forecast-sql-v1", "forecast-sql-v9");
        if (corruption == "point")
            row.Points = row.Points.Skip(1).ToArray();
        if (corruption == "scalar")
            row.Points.First().TemperatureC = 12;
        Assert.Null(ForecastSqlCodec.Read(row));
    }

    [Fact]
    public void NullableQualityLowerBoundAndConditionDisagreementSurviveSqlEncoding()
    {
        var p = Packet();
        var normalizer = new WeatherNormalizer(new());
        var calc = new ConsensusCalculator(normalizer, new(normalizer));
        var metrics = p.Points[0].Metrics.ToDictionary();
        metrics[WeatherMetric.Visibility] = calc.CalculateMetric(
            WeatherMetric.Visibility,
            [
                new(WeatherProviderId.OpenWeather, 10000, MetricQuality.LowerBound),
                new(WeatherProviderId.WeatherApi, 12000, MetricQuality.Available),
            ]
        );
        metrics[WeatherMetric.SeaLevelPressure] = calc.CalculateMetric(
            WeatherMetric.SeaLevelPressure,
            [
                new(WeatherProviderId.OpenMeteo, null, MetricQuality.Missing),
                new(WeatherProviderId.OpenWeather, null, MetricQuality.Invalid),
                new(WeatherProviderId.WeatherApi, null, MetricQuality.Incompatible),
            ]
        );
        var point = p.Points[0] with
        {
            Metrics = metrics,
            MissingMetrics = true,
            Condition = new(
                WeatherCondition.Rain,
                null,
                WeatherProviderId.WeatherApi,
                [WeatherProviderId.WeatherApi],
                [],
                true,
                true
            ),
        };
        p = p with
        {
            Points = p.Points.Select((x, i) => i == 0 ? point : x).ToArray(),
            Status = ForecastStatus.Partial,
        };

        p = ForecastCachePolicy.Project(new(p, Now.AddHours(1)), p.Location, Now)!;
        var row = new ForecastSnapshot();
        var key = Keys().Create(Location.Location.Coordinates, "Europe/Kyiv", Now);
        ForecastSqlCodec.Write(row, key, new(p, Now.AddHours(1)));
        var restored = ForecastSqlCodec.Read(row)!;
        Assert.True(Policy().IsValid(restored, key, Now));
        var actual = restored.Packet.Points[0];
        var pressure = actual.Metrics[WeatherMetric.SeaLevelPressure];
        Assert.Null(pressure.Value);
        Assert.True(pressure.Missing);
        Assert.True(pressure.Invalid);
        Assert.True(pressure.Incompatible);
        Assert.True(actual.Metrics[WeatherMetric.Visibility].LowerBound);
        Assert.Equal(1, actual.Metrics[WeatherMetric.Visibility].SourceCount);
        Assert.Equal(12000, actual.Metrics[WeatherMetric.Visibility].Value);
        Assert.True(actual.Condition.Tie);
        Assert.True(actual.Condition.Disagreement);
        Assert.Null(actual.Condition.IsDay);
        Assert.Equal(ForecastStatus.Partial, restored.Packet.Status);
    }
}
