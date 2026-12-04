using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class WeatherAdapterTests
{
    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo, 2)]
    [InlineData(WeatherProviderId.OpenWeather, 3)]
    [InlineData(WeatherProviderId.MetNorway, 5)]
    public async Task ThreeAdaptersReturnSameContractWithoutInventingUnsupportedValues(WeatherProviderId id, int count)
    {
        await using var host = new WeatherHarness();
        var result = await host.Provider(id).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderStatus.Success, result.Status);
        var forecast = Assert.IsType<NormalizedForecast>(result.Forecast);
        Assert.Equal(count, forecast.Points.Count);
        if (id != WeatherProviderId.OpenWeather)
            Assert.Equal("https://creativecommons.org/licenses/by/4.0/", forecast.Capabilities.LicenseUrl);
        Assert.Equal(WeatherFixtures.Now, forecast.Points[0].ValidAtUtc);
        Assert.All(forecast.Points, point =>
        {
            Assert.Equal(TimeSpan.Zero, point.ValidAtUtc.Offset);
            Assert.Equal(5.25, point.TemperatureC);
            Assert.Equal(0, point.WindSpeedMs);
            Assert.Equal(0, point.CloudCoverPct);
            Assert.Equal(1013.25, point.SeaLevelPressureHpa);
        });
        Assert.Equal(1, host.Handler.Calls);
        if (id == WeatherProviderId.MetNorway)
        {
            Assert.Null(forecast.TimeZoneId);
            Assert.All(forecast.Points, p =>
            {
                Assert.Null(p.FeelsLikeC);
                Assert.Null(p.VisibilityM);
                Assert.Null(p.Condition);
                Assert.Null(p.IsDay);
                Assert.Equal(MetricQuality.Unsupported, p.Quality[WeatherMetric.Visibility]);
            });
            Assert.Contains(forecast.Periods, p => p.EndAtUtc - p.StartAtUtc == TimeSpan.FromHours(6));
            Assert.DoesNotContain(forecast.Points, p => p.ValidAtUtc == WeatherFixtures.Now.AddHours(3));
        }
        else
            Assert.All(forecast.Points, p => Assert.Equal(WeatherCondition.Clear, p.Condition));
        if (id == WeatherProviderId.OpenWeather)
        {
            Assert.Null(forecast.TimeZoneId);
            Assert.All(forecast.Points, p =>
                Assert.Equal(MetricQuality.LowerBound, p.Quality[WeatherMetric.Visibility])
            );
            Assert.Contains("units=metric", host.Handler.Requests.Single().Uri.Query);
        }
        else if (id == WeatherProviderId.OpenMeteo)
        {
            Assert.Equal("Europe/Kyiv", forecast.TimeZoneId);
            Assert.Contains("timeformat=unixtime", host.Handler.Requests.Single().Uri.Query);
            Assert.Contains("wind_speed_unit=ms", host.Handler.Requests.Single().Uri.Query);
        }
    }

    public static IEnumerable<object[]> ErrorCases()
    {
        foreach (var id in Enum.GetValues<WeatherProviderId>())
            foreach (
                var (status, failure) in new[]
                {
                (400, ProviderFailure.InvalidRequest),
                (401, ProviderFailure.Unauthorized),
                (403, ProviderFailure.Forbidden),
                (429, ProviderFailure.RateLimited),
                (500, ProviderFailure.UpstreamUnavailable),
                (502, ProviderFailure.UpstreamUnavailable),
                (503, ProviderFailure.UpstreamUnavailable),
                }
            )
                yield return [id, status, failure];
    }

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public async Task HttpFailuresAreTypedNeverRetriedAndDoNotLeakCredentials(
        WeatherProviderId id,
        int status,
        ProviderFailure failure
    )
    {
        var secretBody = Encoding.UTF8.GetBytes(
            "upstream-sensitive-text " + WeatherHarness.TestKey + WeatherHarness.TestUserAgent
        );
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(secretBody, WeatherFixtures.Now, status, false))
        );
        var result = await host.Provider(id).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(failure, result.Failure);
        Assert.Equal(status, result.HttpStatusCode);
        Assert.Null(result.Forecast);
        Assert.Equal(1, host.Handler.Calls);
        var visible = JsonSerializer.Serialize(result) + string.Join('\n', host.Logs.Lines);
        Assert.DoesNotContain(WeatherHarness.TestKey, visible);
        Assert.DoesNotContain(WeatherHarness.TestUserAgent, visible);
        Assert.DoesNotContain("upstream-sensitive-text", visible);
        Assert.DoesNotContain("appid=", visible);
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo)]
    [InlineData(WeatherProviderId.OpenWeather)]
    [InlineData(WeatherProviderId.MetNorway)]
    [InlineData(WeatherProviderId.WeatherApi)]
    public async Task RetryAfterDefersSubsequentRequestsWithoutRetryLoop(WeatherProviderId id)
    {
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response([], clock.GetUtcNow(), 429, false);
                response.Headers.RetryAfter = new(TimeSpan.FromMinutes(2));
                return Task.FromResult(response);
            },
            clock
        );
        var provider = host.Provider(id);
        var first = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.RateLimited, first.Failure);
        Assert.Equal(WeatherFixtures.Now.AddMinutes(id == WeatherProviderId.MetNorway ? 180 : 2), first.RetryAtUtc);
        clock.Advance(TimeSpan.FromSeconds(119));
        var blocked = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.RateLimited, blocked.Failure);
        Assert.Equal(1, host.Handler.Calls);
        clock.Advance(
            id == WeatherProviderId.MetNorway
                ? TimeSpan.FromHours(3) - TimeSpan.FromSeconds(119)
                : TimeSpan.FromSeconds(1)
        );
        Assert.Equal(
            ProviderFailure.RateLimited,
            (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        Assert.Equal(2, host.Handler.Calls);
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo)]
    [InlineData(WeatherProviderId.OpenWeather)]
    [InlineData(WeatherProviderId.MetNorway)]
    [InlineData(WeatherProviderId.WeatherApi)]
    public async Task NetworkFailureAndInvalidJsonAreIndependentTypedFailures(WeatherProviderId id)
    {
        await using (
            var network = new WeatherHarness(
                (_, _) => throw new HttpRequestException("sensitive URL " + WeatherHarness.TestKey)
            )
        )
        {
            var result = await network.Provider(id).GetForecastAsync(WeatherHarness.Request, default);
            Assert.Equal(ProviderFailure.NetworkError, result.Failure);
            Assert.DoesNotContain(WeatherHarness.TestKey, string.Join('\n', network.Logs.Lines));
        }

        await using var malformed = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response(Encoding.UTF8.GetBytes("{broken"), WeatherFixtures.Now))
        );
        Assert.Equal(
            ProviderFailure.InvalidPayload,
            (await malformed.Provider(id).GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo, false)]
    [InlineData(WeatherProviderId.OpenWeather, false)]
    [InlineData(WeatherProviderId.MetNorway, false)]
    [InlineData(WeatherProviderId.OpenMeteo, true)]
    [InlineData(WeatherProviderId.OpenWeather, true)]
    [InlineData(WeatherProviderId.MetNorway, true)]
    [InlineData(WeatherProviderId.WeatherApi, false)]
    [InlineData(WeatherProviderId.WeatherApi, true)]
    public async Task DeadlineAndCallerCancellationRemainDistinct(WeatherProviderId id, bool callerCancelled)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new WeatherHarness(
            async (_, ct) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    observed.TrySetResult();
                    throw;
                }

                return WeatherHarness.Response([], WeatherFixtures.Now);
            }
        );
        using var cancel = new CancellationTokenSource();
        var pending = host.Provider(id).GetForecastAsync(WeatherHarness.Request, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (callerCancelled)
            cancel.Cancel();
        else
            host.Clock.Advance(TimeSpan.FromSeconds(7));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(callerCancelled ? ProviderFailure.Cancelled : ProviderFailure.Timeout, result.Failure);
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, host.Handler.Calls);
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenMeteo)]
    [InlineData(WeatherProviderId.OpenWeather)]
    [InlineData(WeatherProviderId.MetNorway)]
    [InlineData(WeatherProviderId.WeatherApi)]
    public async Task OversizeBodyWithoutContentLengthIsRejectedAfterBoundedRead(WeatherProviderId id)
    {
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response([], WeatherFixtures.Now);
                response.Content = new StreamContent(new NonSeekableStream(new byte[2097153]));
                response.Content.Headers.ContentType = new("application/json");
                response.Content.Headers.Expires = WeatherFixtures.Now.AddHours(1);
                return Task.FromResult(response);
            }
        );
        Assert.Equal(
            ProviderFailure.ResponseTooLarge,
            (await host.Provider(id).GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
    }

    [Theory]
    [InlineData(WeatherProviderId.OpenWeather)]
    [InlineData(WeatherProviderId.MetNorway)]
    [InlineData(WeatherProviderId.WeatherApi)]
    public async Task MissingSecretDoesNotInvokeHttpOrSubstituteFixture(WeatherProviderId id)
    {
        await using var host = new WeatherHarness(configure: services =>
        {
            services.AddSingleton<IOptions<OpenWeatherOptions>>(Options.Create(new OpenWeatherOptions()));
            services.AddSingleton<IOptions<WeatherApiOptions>>(Options.Create(new WeatherApiOptions()));
            services.AddSingleton<IOptions<MetNorwayOptions>>(Options.Create(new MetNorwayOptions()));
        });
        var result = await host.Provider(id).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderStatus.NotConfigured, result.Status);
        Assert.Equal(ProviderFailure.NotConfigured, result.Failure);
        Assert.Null(result.Forecast);
        Assert.Equal(0, host.Handler.Calls);
    }

    [Fact]
    public async Task MetRedirectsAreBoundedAndPreserveIdentificationOnlyWithinTrustedHttpsEndpoint()
    {
        var count = 0;
        await using (
            var host = new WeatherHarness(
                (request, _) =>
                {
                    if (Interlocked.Increment(ref count) == 1)
                    {
                        var redirect = WeatherHarness.Response([], WeatherFixtures.Now, 302, false);
                        redirect.Headers.Location = new(
                            "https://api.met.no/weatherapi/locationforecast/2.0/compact?lat=50.4546&lon=30.5238"
                        );
                        return Task.FromResult(redirect);
                    }

                    Assert.Equal(WeatherHarness.TestUserAgent, request.Headers.UserAgent.ToString());
                    return Task.FromResult(WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now));
                }
            )
        )
        {
            Assert.True(
                (
                    await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                ).IsSuccess
            );
            Assert.Equal(2, host.Handler.Calls);
        }

        foreach (
            var target in new[]
            {
                "http://api.met.no/weatherapi/locationforecast/2.0/compact",
                "https://other.invalid/",
                "https://api.met.no/other",
            }
        )
        {
            await using var host = new WeatherHarness(
                (_, _) =>
                {
                    var redirect = WeatherHarness.Response([], WeatherFixtures.Now, 302, false);
                    redirect.Headers.Location = new(target);
                    return Task.FromResult(redirect);
                }
            );
            Assert.False(
                (
                    await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                ).IsSuccess
            );
            Assert.Equal(1, host.Handler.Calls);
        }
    }

    [Fact]
    public async Task OpenWeatherNeverFollowsRedirectThatCouldExposeKey()
    {
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response([], WeatherFixtures.Now, 302, false);
                response.Headers.Location = new("https://other.invalid/");
                return Task.FromResult(response);
            }
        );
        Assert.Equal(
            ProviderFailure.UpstreamUnavailable,
            (
                await host.Provider(WeatherProviderId.OpenWeather).GetForecastAsync(WeatherHarness.Request, default)
            ).Failure
        );
        Assert.Equal(1, host.Handler.Calls);
    }

    [Fact]
    public async Task QueueWaitSharesTheAdapterDeadline()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new WeatherHarness(
            async (_, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return WeatherHarness.Response([], WeatherFixtures.Now);
            }
        );
        var provider = host.Provider(WeatherProviderId.OpenMeteo);
        var first = provider.GetForecastAsync(WeatherHarness.Request, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued = provider.GetForecastAsync(WeatherHarness.Request, default);
        host.Clock.Advance(TimeSpan.FromSeconds(7));
        var results = await Task.WhenAll(first, queued).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(results, r => Assert.Equal(ProviderFailure.Timeout, r.Failure));
        Assert.Equal(1, host.Handler.Calls);
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
