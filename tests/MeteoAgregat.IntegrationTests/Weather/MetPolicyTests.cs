using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class MetPolicyTests
{
    [Theory]
    [InlineData(1, 3)]
    [InlineData(5, 5)]
    public async Task NextAllowedIsMaximumOfExpiresAndMinimumAndSurvivesRestart(int expiresHours, int allowedHours)
    {
        var store = new ControlledMetStore();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using (
            var host = new WeatherHarness(
                (_, _) =>
                {
                    var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), clock.GetUtcNow());
                    response.Content.Headers.Expires = clock.GetUtcNow().AddHours(expiresHours);
                    return Task.FromResult(response);
                },
                clock,
                store: store
            )
        )
        {
            var initial = await host.Provider(WeatherProviderId.MetNorway)
                .GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(initial.IsSuccess);
            Assert.Equal(WeatherFixtures.Now.AddHours(expiresHours), initial.Forecast!.Source.HttpExpiresAtUtc);
            Assert.Equal(WeatherFixtures.Now.AddHours(allowedHours), initial.Forecast.Source.NextAllowedRequestAtUtc);
        }

        clock.Advance(TimeSpan.FromHours(expiresHours));
        await using var restarted = new WeatherHarness(clock: clock, store: store);
        var result = await restarted
            .Provider(WeatherProviderId.MetNorway)
            .GetForecastAsync(WeatherHarness.Request, default);
        if (expiresHours < allowedHours)
        {
            Assert.Equal(ProviderFailure.RefreshDeferred, result.Failure);
            Assert.Null(result.Forecast);
            Assert.Null(result.HttpStatusCode);
            Assert.Equal(WeatherFixtures.Now.AddHours(allowedHours), result.RetryAtUtc);
            Assert.Equal(0, restarted.Handler.Calls);
            clock.Advance(TimeSpan.FromHours(allowedHours - expiresHours));
            Assert.True(
                (
                    await restarted
                        .Provider(WeatherProviderId.MetNorway)
                        .GetForecastAsync(WeatherHarness.Request, default)
                ).IsSuccess
            );
        }
        else
            Assert.True(result.IsSuccess);
        Assert.Equal(1, restarted.Handler.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingOrUnknownLastRequestFailsClosedEvenAfterLongWait(bool pending)
    {
        var store = new ControlledMetStore();
        var key = MetCacheKey.From(WeatherHarness.Request);
        store.Entries[key] = new(key)
        {
            RequestPending = pending,
            LastFailure = ProviderFailure.NetworkError,
            NextAllowedAtUtc = WeatherFixtures.Now.AddDays(-2),
            LastAccessedAtUtc = WeatherFixtures.Now.AddDays(-2),
        };
        await using var host = new WeatherHarness(store: store);
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                )
        );
        Assert.All(results, r => Assert.Equal(ProviderFailure.CacheRecoveryRequired, r.Failure));
        Assert.Equal(0, host.Handler.Calls);
        Assert.Equal(0, store.Writes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{broken")]
    [InlineData("{}")]
    public async Task MissingOrCorruptBodyIsNotUsedAsValidatorOrReturnedFresh(string? body)
    {
        var store = new ControlledMetStore();
        var key = MetCacheKey.From(WeatherHarness.Request);
        store.Entries[key] = new(key)
        {
            BodyJson = body,
            LastModified = WeatherFixtures.Now.AddHours(-1).ToString("r"),
            DownloadedAtUtc = WeatherFixtures.Now,
            ValidatedAtUtc = WeatherFixtures.Now,
            LastRequestAtUtc = WeatherFixtures.Now,
            LastHttpStatus = 200,
            HttpExpiresAtUtc = WeatherFixtures.Now.AddHours(1),
            FreshUntilUtc = WeatherFixtures.Now.AddHours(1),
            NextAllowedAtUtc = WeatherFixtures.Now.AddHours(1),
        };
        await using var host = new WeatherHarness(
            (r, _) =>
            {
                Assert.False(r.Headers.Contains("If-Modified-Since"));
                return Task.FromResult(
                    WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now.AddHours(3))
                );
            },
            store: store
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.Equal(
            ProviderFailure.RefreshDeferred,
            (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        Assert.Equal(0, host.Handler.Calls);
        host.Clock.Advance(TimeSpan.FromHours(3));
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.Equal(1, host.Handler.Calls);
    }

    [Fact]
    public async Task LegacySuccessfulCompletionSetsConservativeFloorWithoutChangingFreshness()
    {
        var store = new ControlledMetStore();
        var key = MetCacheKey.From(WeatherHarness.Request);
        store.Entries[key] = new(key)
        {
            BodyJson = System.Text.Encoding.UTF8.GetString(WeatherFixtures.MetNorway()),
            DownloadedAtUtc = WeatherFixtures.Now,
            ValidatedAtUtc = WeatherFixtures.Now,
            LastHttpStatus = 200,
            HttpExpiresAtUtc = WeatherFixtures.Now.AddMinutes(20),
            FreshUntilUtc = WeatherFixtures.Now.AddMinutes(10),
            NextAllowedAtUtc = WeatherFixtures.Now.AddMinutes(20),
        };
        await using var host = new WeatherHarness(store: store);
        Assert.True(
            (
                await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
            ).IsSuccess
        );
        var row = store.Entries[key];
        Assert.Equal(WeatherFixtures.Now, row.LastRequestAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), row.NextAllowedAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddMinutes(10), row.FreshUntilUtc);
        Assert.Equal(0, host.Handler.Calls);
    }

    [Theory]
    [InlineData(-130, MetricQuality.Available)]
    [InlineData(100, MetricQuality.Available)]
    [InlineData(3.25, MetricQuality.Available)]
    [InlineData(-131, MetricQuality.Invalid)]
    [InlineData(101, MetricQuality.Invalid)]
    public async Task ApparentTemperatureIsOptionalMeasuredCelsiusWithSanityBounds(double value, MetricQuality expected)
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.MetNorway(), n =>
        {
            n["properties"]!["meta"]!["units"]!["apparent_air_temperature"] = "celsius";
            n["properties"]!["timeseries"]![0]!["data"]!["instant"]!["details"]!["apparent_air_temperature"] = value;
        });
        var result = await Map(body);
        var p = result.Forecast!.Points[0];
        Assert.Equal(expected, p.Quality[WeatherMetric.FeelsLike]);
        if (expected == MetricQuality.Available)
            Assert.Equal(value, p.FeelsLikeC);
        else
            Assert.Null(p.FeelsLikeC);
        Assert.Equal(5.25, p.TemperatureC);
        Assert.Equal(MetricQuality.Missing, result.Forecast.Points[1].Quality[WeatherMetric.FeelsLike]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrInvalidApparentTemperatureDoesNotBecomeAnArtificialEstimate(bool malformed)
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.MetNorway(), n =>
        {
            if (malformed)
                n["properties"]!["timeseries"]![0]!["data"]!["instant"]!["details"]!["apparent_air_temperature"] =
                    "bad";
        });
        var result = await Map(body);
        Assert.Null(result.Forecast!.Points[0].FeelsLikeC);
        Assert.Equal(
            malformed ? MetricQuality.Invalid : MetricQuality.Missing,
            result.Forecast.Points[0].Quality[WeatherMetric.FeelsLike]
        );
        Assert.Equal(5.25, result.Forecast.Points[0].TemperatureC);
    }

    [Fact]
    public async Task AdvancingClockUsesOneFailureReferenceForBothPersistedRequestTimeAndMinimum()
    {
        var clock = new FakeTimeProvider(WeatherFixtures.Now) { AutoAdvanceAmount = TimeSpan.FromMilliseconds(1) };
        var store = new ControlledMetStore();
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response([], clock.GetUtcNow(), 500, false)),
            clock,
            store: store
        );
        Assert.Equal(
            ProviderFailure.UpstreamUnavailable,
            (await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        var row = Assert.Single(store.Entries).Value;
        Assert.True(row.NextAllowedAtUtc >= row.LastRequestAtUtc!.Value.AddHours(3));
        Assert.Equal(row.LastRequestAtUtc, row.LastAccessedAtUtc);
    }

    private static async Task<ProviderResult> Map(byte[] body)
    {
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(body, WeatherFixtures.Now))
        );
        return await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
    }
}
