using System.Net;
using System.Net.Http.Headers;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class MetFreshnessAcceptanceTests
{
    [Fact]
    public async Task MaxAgeShortensFreshnessWithoutChangingExpiresOrThreeHourRequestFloor()
    {
        var store = new ControlledMetStore();
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
                response.Headers.CacheControl = new()
                {
                    Public = true,
                    MaxAge = TimeSpan.FromSeconds(60)
                };
                return Task.FromResult(response);
            },
            store: store
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        var second = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.RefreshDeferred, second.Failure);
        Assert.Null(second.Forecast);
        Assert.Equal(1, host.Handler.Calls);
        var row = Assert.Single(store.Entries).Value;
        Assert.Equal(WeatherFixtures.Now.AddMinutes(1), row.FreshUntilUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(1), row.HttpExpiresAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), row.NextAllowedAtUtc);
    }

    [Theory]
    [InlineData("no-store")]
    [InlineData("no-cache")]
    [InlineData("private")]
    public async Task ResponseDisallowingSharedReuseCannotBecomeFreshSqlBody(string directive)
    {
        var store = new ControlledMetStore();
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
                response.Headers.CacheControl = CacheControlHeaderValue.Parse(directive);
                return Task.FromResult(response);
            },
            store: store
        );
        var result = await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.CacheProtocolError, result.Failure);
        Assert.Null(result.Forecast);
        var row = Assert.Single(store.Entries).Value;
        Assert.Null(row.BodyJson);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), row.NextAllowedAtUtc);
        Assert.Contains(host.Logs.Lines, line => line.Contains("Reason cache_control_" + directive.Replace('-', '_')));
    }

    [Theory]
    [InlineData(30, 60, 30)]
    [InlineData(600, 60, 60)]
    [InlineData(7200, 10800, 3600)]
    public async Task StrictestExplicitLifetimeCannotExtendRawExpires(int maxAge, int sharedAge, int seconds)
    {
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
                response.Headers.CacheControl = new()
                {
                    MaxAge = TimeSpan.FromSeconds(maxAge),
                    SharedMaxAge = TimeSpan.FromSeconds(sharedAge),
                };
                return Task.FromResult(response);
            }
        );
        var result = await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
        Assert.True(result.IsSuccess);
        Assert.Equal(WeatherFixtures.Now.AddSeconds(seconds), result.Forecast!.Source.HttpExpiresAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), result.Forecast.Source.NextAllowedRequestAtUtc);
    }

    [Theory]
    [InlineData("future_date", "date_in_future")]
    [InlineData("exhausted_age", "freshness_not_future")]
    [InlineData("age_without_date", "missing_date_for_freshness")]
    public async Task UnusableDateAgeHasSpecificSafeReasonAndCannotBecomeFresh(string scenario, string reason)
    {
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
                if (scenario == "future_date")
                    response.Headers.Date = WeatherFixtures.Now.AddMinutes(10);
                if (scenario == "exhausted_age")
                    response.Headers.Age = TimeSpan.FromHours(2);
                if (scenario == "age_without_date")
                {
                    response.Headers.Date = null;
                    response.Headers.Age = TimeSpan.FromMinutes(20);
                }

                return Task.FromResult(response);
            }
        );
        var result = await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.CacheProtocolError, result.Failure);
        Assert.Null(result.Forecast);
        Assert.Equal(1, host.Handler.Calls);
        Assert.Contains(host.Logs.Lines, line => line.Contains("Reason " + reason));
    }

    [Fact]
    public async Task BodyTransferCannotResurrectAnExpiryThatElapsedAfterHeaders()
    {
        WeatherHarness? harness = null;
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response([], WeatherFixtures.Now);
                response.Content.Dispose();
                response.Content = new DelayedBody(() => harness!.Clock.Advance(TimeSpan.FromSeconds(2)));
                response.Content.Headers.ContentType = new("application/json");
                response.Content.Headers.Expires = WeatherFixtures.Now.AddSeconds(1);
                return Task.FromResult(response);
            }
        );
        harness = host;
        var result = await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.CacheProtocolError, result.Failure);
        Assert.Contains(host.Logs.Lines, line => line.Contains("Reason expires_elapsed_during_body"));
    }

    [Fact]
    public async Task DiagnosticsDoNotEchoUnknownCacheControlValues()
    {
        const string privateFixture = "fixture-sensitive-extension-value";
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
                response.Headers.CacheControl = new()
                {
                    NoStore = true
                };
                response.Headers.CacheControl.Extensions.Add(new("x-untrusted", privateFixture));
                return Task.FromResult(response);
            }
        );
        Assert.Equal(
            ProviderFailure.CacheProtocolError,
            (await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        Assert.DoesNotContain(privateFixture, string.Join('\n', host.Logs.Lines));
    }

    private sealed class DelayedBody(Action advance) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            advance();
            await stream.WriteAsync(WeatherFixtures.MetNorway());
        }
    }
}
