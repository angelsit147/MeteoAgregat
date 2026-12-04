using System.Net;
using System.Net.Http.Json;
using System.Text;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Infrastructure.Geocoding;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.IntegrationTests;

public sealed class ReverseGeocodingTests
{
    private const string Key = "fixture-only-reverse-key";
    private const string Body = """
        [{"name":"Stanyshivka","local_names":{"uk":"Станишівка"},"state":"Житомирська область","country":"UA","lat":12,"lon":13}]
        """;

    [Fact]
    public async Task RegisteredClientDoesNotLogKeyOrCoordinateQuery()
    {
        await using var harness = new Weather.WeatherHarness(configure: services =>
            services
                .AddHttpClient<IReverseGeocodingProvider, OpenWeatherReverseGeocodingClient>()
                .ConfigurePrimaryHttpMessageHandler(() => new Handler((_, _) => Task.FromResult(Response(200, Body))))
        );
        await harness
            .Services.GetRequiredService<IReverseGeocodingProvider>()
            .LookupAsync(new(50.1234m, 30.5678m), default);
        var logs = string.Join("\n", harness.Logs.Lines);
        Assert.DoesNotContain(Weather.WeatherHarness.TestKey, logs);
        Assert.DoesNotContain("appid=", logs);
        Assert.DoesNotContain("50.1234", logs);
    }

    [Fact]
    public async Task PreviewSharesExistingLocationRateLimit()
    {
        await using var factory = new ApplicationFactory(configure: services =>
        {
            services.AddSingleton<IReverseGeocodingProvider, FakeReverse>();
            services.Configure<MeteoAgregat.Web.Configuration.LocationEndpointOptions>(options =>
                options.RequestsPerMinute = 2
            );
        });
        using var client = factory.CreateHttpsClient();
        await LocationsHttpTests.AddCsrf(client);
        using var first = await client.PostAsJsonAsync("/api/locations/preview", new
        {
            lat = 0,
            lon = 0
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var limited = await client.PostAsJsonAsync("/api/locations/preview", new
        {
            lat = 0,
            lon = 0
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task SuccessfulLabelDoesNotExposeOrSubstituteCoordinates()
    {
        using var handler = new Handler(
            (request, _) =>
            {
                Assert.Equal("https", request.RequestUri!.Scheme);
                Assert.Equal("/geo/1.0/reverse", request.RequestUri.AbsolutePath);
                Assert.Contains("lat=50.1234&lon=30.5678&limit=1&appid=", request.RequestUri.Query);
                return Task.FromResult(Response(200, Body));
            }
        );
        using var client = new HttpClient(handler);
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        var provider = Create(client, gate);
        var result = await provider.LookupAsync(new(50.123456m, 30.567891m), default);
        Assert.Equal(new LocationPreview("Станишівка", "Житомирська область", "UA"), result);
    }

    [Theory]
    [InlineData(400, LocationError.GeocodingUnavailable)]
    [InlineData(401, LocationError.ProviderCredentialsRejected)]
    [InlineData(403, LocationError.ProviderCredentialsRejected)]
    [InlineData(429, LocationError.ProviderRateLimited)]
    [InlineData(500, LocationError.GeocodingUnavailable)]
    [InlineData(502, LocationError.GeocodingUnavailable)]
    [InlineData(503, LocationError.GeocodingUnavailable)]
    public async Task StatusIsTypedAndProviderBodyNeverEscapes(int status, LocationError error)
    {
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(Response(status, Key))));
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        var exception = await Assert.ThrowsAsync<LocationException>(() =>
            Create(client, gate).LookupAsync(new(0, 0), default)
        );
        Assert.Equal(error, exception.Error);
        Assert.DoesNotContain(Key, exception.ToString());
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("{}")]
    [InlineData("[{}]")]
    [InlineData("[{\"name\":5,\"country\":\"UA\"}]")]
    [InlineData("[{\"name\":\"Place\",\"country\":\"UKR\"}]")]
    [InlineData("[{\"name\":\"Place\",\"country\":\"UA\",\"state\":7}]")]
    [InlineData("[{\"name\":\"Place\",\"country\":\"UA\",\"local_names\":false}]")]
    public async Task InvalidPayloadIsSafe(string body)
    {
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(Response(200, body))));
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        var exception = await Assert.ThrowsAsync<LocationException>(() =>
            Create(client, gate).LookupAsync(new(0, 0), default)
        );
        Assert.Equal(LocationError.InvalidProviderResponse, exception.Error);
    }

    [Fact]
    public async Task EmptyResultsAreNotInvented()
    {
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(Response(200, "[]"))));
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        Assert.Null(await Create(client, gate).LookupAsync(new(0, 0), default));
    }

    [Fact]
    public async Task MissingKeyDoesNotSendHttp()
    {
        using var client = new HttpClient(new Handler((_, _) => throw new InvalidOperationException("Must not send")));
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        var provider = new OpenWeatherReverseGeocodingClient(
            client,
            new(TimeProvider.System, gate, HttpOptions()),
            Options.Create(new OpenWeatherOptions()),
            Options.Create(new GeocodingOptions())
        );
        var exception = await Assert.ThrowsAsync<LocationException>(() => provider.LookupAsync(new(0, 0), default));
        Assert.Equal(LocationError.ProviderNotConfigured, exception.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndProviderDeadlineRemainDistinct(bool caller)
    {
        using var cancellation = new CancellationTokenSource();
        using var client = new HttpClient(
            new Handler(
                (_, token) =>
                {
                    if (caller)
                        cancellation.Cancel();
                    throw new OperationCanceledException(token);
                }
            )
        );
        using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
        if (caller)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                Create(client, gate).LookupAsync(new(0, 0), cancellation.Token)
            );
        else
            Assert.Equal(
                LocationError.GeocodingTimeout,
                (
                    await Assert.ThrowsAsync<LocationException>(() =>
                        Create(client, gate).LookupAsync(new(0, 0), default)
                    )
                ).Error
            );
    }

    [Fact]
    public async Task NetworkAndOversizedResponsesAreBounded()
    {
        foreach (var network in new[] { true, false })
        {
            using var client = new HttpClient(
                new Handler(
                    (_, _) =>
                        network
                            ? throw new HttpRequestException(Key)
                            : Task.FromResult(Response(200, new string('x', 5000)))
                )
            );
            using var gate = new WeatherRequestGate(TimeProvider.System, HttpOptions());
            var exception = await Assert.ThrowsAsync<LocationException>(() =>
                Create(client, gate).LookupAsync(new(0, 0), default)
            );
            Assert.Equal(
                network ? LocationError.GeocodingUnavailable : LocationError.InvalidProviderResponse,
                exception.Error
            );
            Assert.DoesNotContain(Key, exception.ToString());
        }
    }

    [Fact]
    public async Task PreviewRequiresCsrfAndOriginAndDoesNotWriteLocationStore()
    {
        await using var factory = new ApplicationFactory(configure: services =>
        {
            services.AddSingleton<IReverseGeocodingProvider, FakeReverse>();
            services.AddScoped<ILocationStore, NoWrites>();
        });
        using var client = factory.CreateHttpsClient();
        var body = new
        {
            lat = 50m,
            lon = 30m
        };
        using var invalid = await client.PostAsJsonAsync("/api/locations/preview", body);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await LocationsHttpTests.AddCsrf(client);
        using var ok = await client.PostAsJsonAsync("/api/locations/preview", body);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True(ok.Headers.CacheControl!.NoStore);
        Assert.Equal("Станишівка", (await ok.Content.ReadFromJsonAsync<LocationPreview>())!.Name);
        client.DefaultRequestHeaders.Add("Origin", "https://other.invalid");
        using var forbidden = await client.PostAsJsonAsync("/api/locations/preview", body);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, null)]
    [InlineData(91, 0)]
    [InlineData(0, -181)]
    public async Task PreviewRejectsInvalidCoordinates(int? latitude, int? longitude)
    {
        await using var factory = new ApplicationFactory(configure: services =>
            services.AddSingleton<IReverseGeocodingProvider, FakeReverse>()
        );
        using var client = factory.CreateHttpsClient();
        await LocationsHttpTests.AddCsrf(client);
        using var response = await client.PostAsJsonAsync(
            "/api/locations/preview",
            new
            {
                lat = latitude,
                lon = longitude
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static IOptions<WeatherHttpOptions> HttpOptions() =>
        Options.Create(
            new WeatherHttpOptions
            {
                OpenWeatherIntervalMs = 0,
                BackoffJitterMs = 0,
                MaxResponseBytes = 4096,
            }
        );

    private static OpenWeatherReverseGeocodingClient Create(HttpClient client, WeatherRequestGate gate) =>
        new(
            client,
            new(TimeProvider.System, gate, HttpOptions()),
            Options.Create(new OpenWeatherOptions { ApiKey = Key }),
            Options.Create(new GeocodingOptions { MaxResponseBytes = 4096 })
        );

    private static HttpResponseMessage Response(int status, string body) =>
        new((HttpStatusCode)status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            send(request, token);
    }

    private sealed class FakeReverse : IReverseGeocodingProvider
    {
        public Task<LocationPreview?> LookupAsync(Coordinates coordinates, CancellationToken token) =>
            Task.FromResult<LocationPreview?>(new("Станишівка", "Житомирська область", "UA"));
    }

    private sealed class NoWrites : ILocationStore
    {
        public Task<LocationRef> GetOrAddAsync(LocationCandidate location, CancellationToken token) =>
            throw new InvalidOperationException("Preview must not persist a location.");
    }
}
