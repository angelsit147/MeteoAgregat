using System.Net;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Web.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests;

public sealed class ForecastsHttpTests
{
    internal static readonly DateTimeOffset Now = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);
    internal static readonly LocationRef Kyiv = new(
        Guid.Parse("daf3c7fe-47c4-44a9-b382-8824d950c875"),
        new("open-meteo", "703448", "Київ", "Місто Київ", "Україна", "UA", new(50.4546m, 30.5238m), "Europe/Kyiv")
    );

    internal static ProviderResult Fixture(WeatherProviderId id, bool emptyFirst = false)
    {
        var points = TimeAligner.CreateGrid(Kyiv, [], Now)
            .Slots.Select(
                (t, i) =>
                    new NormalizedForecastPoint(
                        t,
                        emptyFirst && i == 0 ? null : 10 + (int)id,
                        9,
                        5,
                        50,
                        30,
                        1000,
                        12000,
                        WeatherCondition.Clear,
                        true,
                        "fixture",
                        Enum.GetValues<WeatherMetric>().ToDictionary(m => m, _ => MetricQuality.Available)
                    )
            )
            .ToArray();
        return new(
            id,
            ProviderStatus.Success,
            ProviderFailure.None,
            new(
                id,
                Kyiv.Location.Coordinates,
                null,
                "Europe/Kyiv",
                new(Now, Now, null, null, null, WeatherTransport.Download, 200),
                new(
                    Enum.GetValues<WeatherMetric>().ToHashSet(),
                    false,
                    true,
                    5,
                    "test",
                    "test",
                    "https://example.invalid/"
                ),
                points,
                [],
                new Dictionary<string, int>()
            ),
            200
        );
    }

    internal sealed class FixtureProvider(WeatherProviderId id, Func<WeatherProviderId, ProviderResult> get)
        : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities => Fixture(id).Forecast!.Capabilities;

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(get(id));
        }
    }

    private sealed class Reader(bool broken = false) : IConfirmedLocationReader
    {
        public Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken ct)
        {
            if (broken)
                throw new LocationException(LocationError.StorageUnavailable);
            return Task.FromResult(id == Kyiv.LocationId ? Kyiv : null);
        }
    }

    internal static void Configure(IServiceCollection services, Func<WeatherProviderId, ProviderResult>? result = null)
    {
        services.Configure<MeteoAgregat.Infrastructure.Forecasting.ForecastCacheOptions>(o => o.Enabled = false);
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now));
        services.RemoveAll<IWeatherProvider>();
        foreach (var id in Enum.GetValues<WeatherProviderId>())
            services.AddSingleton<IWeatherProvider>(new FixtureProvider(id, result ?? (id => Fixture(id))));
    }

    private static ApplicationFactory Factory(
        Func<WeatherProviderId, ProviderResult>? result = null,
        bool broken = false,
        int limit = 30
    ) =>
        new(configure: services =>
        {
            Configure(services, result);
            services.AddSingleton<IConfirmedLocationReader>(new Reader(broken));
            services.Configure<ForecastEndpointOptions>(o => o.RequestsPerMinute = limit);
        });

    [Theory]
    [InlineData("complete")]
    [InlineData("partial")]
    [InlineData("degraded")]
    public async Task ApiHasFiveDatesActualMetricsProvenanceAndHonestUncachedMetadata(string state)
    {
        await using var app = Factory(id =>
            state == "degraded" && id != WeatherProviderId.OpenMeteo
                ? ProviderResult.Fail(id, ProviderFailure.RefreshDeferred)
                : Fixture(id, state == "partial")
        );
        using var client = app.CreateHttpsClient();
        using var response = await client.GetAsync("/api/forecasts?locationId=" + Kyiv.LocationId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(state, root.GetProperty("status").GetString());
        Assert.Equal("Europe/Kyiv", root.GetProperty("location").GetProperty("timeZoneId").GetString());
        Assert.Equal(5, root.GetProperty("days").GetArrayLength());
        Assert.False(root.GetProperty("cacheHit").GetBoolean());
        Assert.False(root.GetProperty("cachePersisted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("expiresAtUtc").ValueKind);
        Assert.Equal(4, root.GetProperty("providerResults").GetArrayLength());
        var point = root.GetProperty("points")[state == "partial" ? 1 : 0];
        var temperature = point.GetProperty("metrics").GetProperty("temperature");
        Assert.Equal(state == "degraded" ? 1 : 4, temperature.GetProperty("sourceCount").GetInt32());
        Assert.Equal(state == "degraded" ? 10 : 11.5, temperature.GetProperty("value").GetDouble());
        Assert.Equal(4, temperature.GetProperty("contributions").GetArrayLength());
        if (state == "partial")
            Assert.Equal(JsonValueKind.Null, root.GetProperty("points")[0].GetProperty("temperatureC").ValueKind);
    }

    [Theory]
    [InlineData("", 400)]
    [InlineData("not-a-guid", 400)]
    [InlineData("00000000-0000-0000-0000-000000000000", 400)]
    [InlineData("7be37294-a803-47a4-a808-5a540403bb2d", 404)]
    public async Task InvalidAndUnknownLocationsAreControlled(string id, int expected)
    {
        await using var app = Factory();
        using var client = app.CreateHttpsClient();
        using var response = await client.GetAsync("/api/forecasts?locationId=" + id);
        Assert.Equal(expected, (int)response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.TryGetProperty("code", out _));
        Assert.True(json.RootElement.TryGetProperty("traceId", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoTemperatureOrUnavailableSqlReturns503WithoutSecrets(bool brokenSql)
    {
        await using var app = Factory(id => ProviderResult.Fail(id, ProviderFailure.Unauthorized), brokenSql);
        using var client = app.CreateHttpsClient();
        using var response = await client.GetAsync("/api/forecasts?locationId=" + Kyiv.LocationId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            brokenSql ? "location_storage_unavailable" : "forecast_unavailable",
            json.RootElement.GetProperty("code").GetString()
        );
        Assert.False(json.RootElement.TryGetProperty("exception", out _));
    }

    [Fact]
    public async Task RateLimitReturns429WithRetryAfter()
    {
        await using var app = Factory(limit: 1);
        using var client = app.CreateHttpsClient();
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.GetAsync("/api/forecasts?locationId=" + Kyiv.LocationId)).StatusCode
        );
        var response = await client.GetAsync("/api/forecasts?locationId=" + Kyiv.LocationId);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [Fact]
    public async Task HttpCancellationReachesEveryPendingProvider()
    {
        var entered = 0;
        var cancelled = 0;
        var allEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = new ApplicationFactory(configure: services =>
        {
            Configure(services);
            services.AddSingleton<IConfirmedLocationReader>(new Reader());
            services.RemoveAll<IWeatherProvider>();
            foreach (var id in Enum.GetValues<WeatherProviderId>())
                services.AddSingleton<IWeatherProvider>(new PendingProvider(id, async ct =>
                    {
                        if (Interlocked.Increment(ref entered) == 4)
                            allEntered.TrySetResult();
                        try
                        {
                            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                        }
                        finally
                        {
                            if (ct.IsCancellationRequested && Interlocked.Increment(ref cancelled) == 4)
                                allCancelled.TrySetResult();
                        }

                        return Fixture(id);
                    }));
        });
        using var client = app.CreateHttpsClient();
        using var cancel = new CancellationTokenSource();
        var pending = client.GetAsync("/api/forecasts?locationId=" + Kyiv.LocationId, cancel.Token);
        await allEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, cancelled);
        app.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>().StopApplication();
        await allCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class PendingProvider(WeatherProviderId id, Func<CancellationToken, Task<ProviderResult>> get)
        : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities => Fixture(id).Forecast!.Capabilities;

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken ct) => get(ct);
    }
}
