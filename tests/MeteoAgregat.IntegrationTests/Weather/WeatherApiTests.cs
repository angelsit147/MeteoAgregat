using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders;
using MeteoAgregat.Web.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class WeatherApiTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task CalendarDatesAndConfiguredHorizonAreHonouredWithoutFabricatingDays(int days)
    {
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(WeatherFixtures.WeatherApi(days), WeatherFixtures.Now)),
            configure: services => services.Configure<WeatherApiOptions>(o => o.ForecastDays = days)
        );
        var result = await host.Provider(WeatherProviderId.WeatherApi)
            .GetForecastAsync(WeatherHarness.Request, default);
        Assert.True(result.IsSuccess);
        var f = result.Forecast!;
        Assert.Equal(days * 24, f.Points.Count);
        Assert.Equal(days, f.Capabilities.NominalHorizonDays);
        Assert.Equal("Europe/Kyiv", f.TimeZoneId);
        Assert.Equal(WeatherFixtures.Now.AddHours(-14), f.Points[0].ValidAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddDays(days - 1).AddHours(9), f.Points[^1].ValidAtUtc);
        Assert.Contains("days=" + days, host.Handler.Requests.Single().Uri.Query);
        Assert.Contains("/v1/forecast.json", host.Handler.Requests.Single().Uri.AbsolutePath);
        Assert.All(f.Points, p =>
        {
            Assert.Equal(5.25, p.TemperatureC);
            Assert.Equal(3.1, p.FeelsLikeC);
            Assert.Equal(5, p.WindSpeedMs);
            Assert.Equal(60, p.HumidityPct);
            Assert.Equal(0, p.CloudCoverPct);
            Assert.Equal(20000, p.VisibilityM);
            Assert.Null(p.SeaLevelPressureHpa);
            Assert.Equal(MetricQuality.Incompatible, p.Quality[WeatherMetric.SeaLevelPressure]);
            Assert.Equal(WeatherCondition.Clear, p.Condition);
            Assert.Equal(TimeSpan.Zero, p.ValidAtUtc.Offset);
        });
        Assert.DoesNotContain(WeatherMetric.SeaLevelPressure, f.Capabilities.InstantMetrics);
        Assert.Contains("WeatherAPI.com", f.Capabilities.Attribution);
        Assert.Equal("https://www.weatherapi.com/terms.aspx", f.Capabilities.TermsUrl);
        Assert.Equal(1440, f.Capabilities.MaxForecastCacheMinutes);
        var output = JsonSerializer.Serialize(result) + string.Join('\n', host.Logs.Lines);
        Assert.DoesNotContain(WeatherHarness.TestKey, output);
        Assert.DoesNotContain("key=", output);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public async Task EveningRequestAndSparseThirdDayDoNotBecomeRolling72Hours(int thirdDayHours)
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.WeatherApi(), n =>
        {
            var hours = (JsonArray)n["forecast"]!["forecastday"]![2]!["hour"]!;
            while (hours.Count > thirdDayHours)
                hours.RemoveAt(hours.Count - 1);
        });
        var clock = new FakeTimeProvider(WeatherFixtures.Now.AddHours(9));
        var result = await Map(body, clock);
        Assert.Equal(48 + thirdDayHours, result.Forecast!.Points.Count);
        Assert.True((result.Forecast.Points[^1].ValidAtUtc - clock.GetUtcNow()).TotalHours < 72);
        Assert.DoesNotContain(result.Forecast.Points, p => p.ValidAtUtc >= WeatherFixtures.Now.AddDays(3));
    }

    [Theory]
    [InlineData("2026-03-29T00:00:00Z", 1774746000L, 1774749600L)]
    [InlineData("2026-10-25T00:00:00Z", 1792886400L, 1792890000L)]
    public async Task EpochKeepsDstInstantsDistinctRegardlessOfAmbiguousLocalText(string start, long a, long b)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse(start));
        var date = TimeZoneInfo
            .ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv"))
            .ToString("yyyy-MM-dd");
        var body = WeatherFixtures.Edit(WeatherFixtures.WeatherApi(1), n =>
        {
            n["forecast"]!["forecastday"]![0]!["date"] = date;
            var hours = (JsonArray)n["forecast"]!["forecastday"]![0]!["hour"]!;
            while (hours.Count > 2)
                hours.RemoveAt(hours.Count - 1);
            hours[0]!["time_epoch"] = a;
            hours[1]!["time_epoch"] = b;
            hours[0]!["time"] = "ambiguous or deliberately incorrect local time";
            hours[1]!["time"] = "ambiguous or deliberately incorrect local time";
        });
        var result = await Map(body, clock);
        Assert.True(result.IsSuccess);
        Assert.Equal(
            new[] { DateTimeOffset.FromUnixTimeSeconds(a), DateTimeOffset.FromUnixTimeSeconds(b) },
            result.Forecast!.Points.Select(p => p.ValidAtUtc)
        );
        Assert.Equal(
            TimeSpan.FromHours(1),
            result.Forecast.Points[1].ValidAtUtc - result.Forecast.Points[0].ValidAtUtc
        );
    }

    [Fact]
    public async Task LocalDateUsesSelectedLocationAcrossUtcMidnight()
    {
        var clock = new FakeTimeProvider(WeatherFixtures.Now.AddHours(-13));
        var result = await Map(WeatherFixtures.WeatherApi(), clock);
        Assert.True(result.IsSuccess);
        Assert.Equal(72, result.Forecast!.Points.Count);
        Assert.Equal(WeatherFixtures.Now.AddHours(-14), result.Forecast.Points[0].ValidAtUtc);
    }

    [Fact]
    public async Task InvalidFieldsDuplicatesAndEpochsDoNotDestroyOtherMetrics()
    {
        var body = WeatherFixtures.Edit(WeatherFixtures.WeatherApi(1), n =>
        {
            var h = n["forecast"]!["forecastday"]![0]!["hour"]!;
            h[0]!["temp_c"] = "bad";
            h[0]!["feelslike_c"] = null;
            h[0]!["humidity"] = 101;
            h[0]!["cloud"] = -1;
            h[0]!["vis_km"] = "20 miles";
            h[0]!["condition"]!["code"] = 9999;
            h[0]!["is_day"] = 5;
            h[1]!["time_epoch"] = h[0]!["time_epoch"]!.DeepClone();
            h[2]!["time_epoch"] = "not an epoch";
            h[3]!["time_epoch"] = long.MaxValue;
            h[4]!["time_epoch"] = WeatherFixtures.Now.AddDays(1).ToUnixTimeSeconds();
        });
        var result = await Map(body);
        Assert.Equal(ProviderStatus.Partial, result.Status);
        Assert.Equal(20, result.Forecast!.Points.Count);
        var p = result.Forecast.Points[0];
        Assert.Null(p.TemperatureC);
        Assert.Null(p.FeelsLikeC);
        Assert.Null(p.HumidityPct);
        Assert.Null(p.CloudCoverPct);
        Assert.Null(p.VisibilityM);
        Assert.Null(p.IsDay);
        Assert.Equal(WeatherCondition.Unknown, p.Condition);
        Assert.Equal(5, p.WindSpeedMs);
        Assert.Equal(MetricQuality.Missing, p.Quality[WeatherMetric.FeelsLike]);
        Assert.Equal(MetricQuality.Invalid, p.Quality[WeatherMetric.Temperature]);
        Assert.Equal(1, result.Forecast.Warnings["duplicate_timestamp"]);
    }

    [Theory]
    [InlineData("{}", ProviderFailure.InvalidPayload)]
    [InlineData("{broken", ProviderFailure.InvalidPayload)]
    [InlineData(
        "{\"location\":{\"lat\":50.4546,\"lon\":30.5238},\"forecast\":{\"forecastday\":[]}}",
        ProviderFailure.NoUsableData
    )]
    [InlineData(
        "{\"location\":{\"lat\":50.4546,\"lon\":30.5238},\"forecast\":{\"forecastday\":[{\"date\":\"2026-11-08\",\"hour\":[]}]}}",
        ProviderFailure.NoUsableData
    )]
    public async Task ChangedFormatEmptyArraysAndMalformedJsonAreTyped(string json, ProviderFailure expected) =>
        Assert.Equal(expected, (await Map(Encoding.UTF8.GetBytes(json))).Failure);

    [Theory]
    [InlineData(1002, ProviderFailure.Unauthorized)]
    [InlineData(1003, ProviderFailure.InvalidRequest)]
    [InlineData(1006, ProviderFailure.InvalidRequest)]
    [InlineData(2006, ProviderFailure.Unauthorized)]
    [InlineData(2007, ProviderFailure.QuotaExceeded)]
    [InlineData(2008, ProviderFailure.Forbidden)]
    [InlineData(2009, ProviderFailure.PlanRestricted)]
    [InlineData(9999, ProviderFailure.UpstreamUnavailable)]
    public async Task ErrorCodesAreTypedAndUpstreamMessageIsNeverEchoed(int code, ProviderFailure expected)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            error = new
            {
                code,
                message = WeatherHarness.TestKey
            }
        });
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(body, WeatherFixtures.Now, 403))
        );
        var result = await host.Provider(WeatherProviderId.WeatherApi)
            .GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(expected, result.Failure);
        Assert.Equal(403, result.HttpStatusCode);
        Assert.Equal(1, host.Handler.Calls);
        Assert.DoesNotContain(
            WeatherHarness.TestKey,
            JsonSerializer.Serialize(result) + string.Join('\n', host.Logs.Lines)
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public async Task InvalidHorizonFailsSafeStartupValidation(int days)
    {
        await using var factory = new ApplicationFactory(configure: s =>
            s.Configure<WeatherApiOptions>(o => o.ForecastDays = days)
        );
        Assert.Throws<OptionsValidationException>(() => factory.CreateHttpsClient());
    }

    [Fact]
    public async Task FourUniqueProvidersRemainIndependentWhenFourthHasNoKey()
    {
        await using var host = new WeatherHarness(configure: s => s.Configure<WeatherApiOptions>(o => o.ApiKey = null));
        var providers = host.Services.GetServices<IWeatherProvider>().ToArray();
        Assert.Equal(4, providers.Length);
        Assert.Equal(4, providers.Select(p => p.Id).Distinct().Count());
        var results = await Task.WhenAll(providers.Select(p => p.GetForecastAsync(WeatherHarness.Request, default)));
        Assert.Equal(3, results.Count(r => r.IsSuccess));
        Assert.Equal(
            ProviderStatus.NotConfigured,
            results.Single(r => r.Provider == WeatherProviderId.WeatherApi).Status
        );
        Assert.False(WeatherSmoke.IsLiveAcceptanceComplete(results));
        Assert.False(WeatherSmoke.IsLiveAcceptanceComplete(results.Where(r => r.IsSuccess).ToArray()));
        var four = Enum.GetValues<WeatherProviderId>()
            .Select(id => new ProviderResult(id, ProviderStatus.Success, ProviderFailure.None))
            .ToArray();
        Assert.True(WeatherSmoke.IsLiveAcceptanceComplete(four));
        Assert.False(WeatherSmoke.IsLiveAcceptanceComplete([.. four, four[0]]));
        Assert.Equal(3, host.Handler.Calls);
        var near = results
            .Where(r => r.IsSuccess)
            .SelectMany(r => r.Forecast!.Points)
            .Where(p => p.ValidAtUtc == WeatherFixtures.Now)
            .ToArray();
        Assert.Equal(3, near.Count(p => p.TemperatureC.HasValue));
        Assert.Equal(2, near.Count(p => p.FeelsLikeC.HasValue));
        Assert.Equal(2, near.Count(p => p.VisibilityM.HasValue));
        Assert.DoesNotContain(results.Single(r => r.Provider == WeatherProviderId.MetNorway).Forecast!.Points, p =>
            p.ValidAtUtc == WeatherFixtures.Now.AddHours(3)
        );
    }

    [Fact]
    public async Task WeatherApiDoesNotFollowRedirectOrLeakKey()
    {
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response([], WeatherFixtures.Now, 302);
                response.Headers.Location = new("https://other.invalid/");
                return Task.FromResult(response);
            }
        );
        Assert.Equal(
            ProviderFailure.UpstreamUnavailable,
            (
                await host.Provider(WeatherProviderId.WeatherApi).GetForecastAsync(WeatherHarness.Request, default)
            ).Failure
        );
        Assert.Equal(1, host.Handler.Calls);
        Assert.DoesNotContain(WeatherHarness.TestKey, string.Join('\n', host.Logs.Lines));
    }

    [Fact]
    public async Task InvalidConfiguredKeyAndSuccessStatusErrorEnvelopeAreSafeFailures()
    {
        const string sentinel = "private-key-sentinel\r\nInjected";
        await using (
            var factory = new ApplicationFactory(configure: s =>
                s.Configure<WeatherApiOptions>(o => o.ApiKey = sentinel)
            )
        )
        {
            var error = Assert.Throws<OptionsValidationException>(() => factory.CreateHttpsClient());
            Assert.DoesNotContain(sentinel, error.Message);
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                error = new
                {
                    code = 2009,
                    message = WeatherHarness.TestKey
                }
            }
        );
        var result = await Map(body);
        Assert.Equal(ProviderFailure.PlanRestricted, result.Failure);
        Assert.DoesNotContain(WeatherHarness.TestKey, JsonSerializer.Serialize(result));
    }

    private static async Task<ProviderResult> Map(byte[] body, FakeTimeProvider? clock = null)
    {
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(body, clock?.GetUtcNow() ?? WeatherFixtures.Now)),
            clock
        );
        return await host.Provider(WeatherProviderId.WeatherApi).GetForecastAsync(WeatherHarness.Request, default);
    }
}
