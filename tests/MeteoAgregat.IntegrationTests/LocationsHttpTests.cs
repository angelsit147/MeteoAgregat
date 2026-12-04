using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MeteoAgregat.Web.Configuration;
using MeteoAgregat.Web.Controllers;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

public sealed class LocationsHttpTests
{
    [Fact]
    public async Task SearchReturnsDistinctAmbiguousCitiesWithMetadataAndCachesWithoutSql()
    {
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                Assert.Contains("language=uk", request.RequestUri!.Query);
                Assert.Contains("count=50", request.RequestUri.Query);
                var other = GeocodingTestHandler
                    .City.Replace("703448", "704213")
                    .Replace("50.45466", "47.86401")
                    .Replace("Місто Київ", "Миколаївська область");
                return Task.FromResult(
                    GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City},{other},{other}]}}")
                );
            }
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/api/locations/search?q=%20%D0%9A%D0%B8%D1%97%D0%B2%20");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var cities = (await response.Content.ReadFromJsonAsync<LocationResponse[]>())!;
        Assert.Equal(2, cities.Length);
        Assert.Equal("Київ", cities[0].Name);
        Assert.Equal("Україна", cities[0].Country);
        Assert.Equal("Місто Київ", cities[0].AdminRegion);
        Assert.Equal("Europe/Kyiv", cities[0].TimeZoneId);
        Assert.Equal(50.4546m, cities[0].Latitude);
        Assert.All(cities, x => Assert.Null(x.LocationId));
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.GetAsync("/api/locations/search?q=%D0%9A%D0%B8%D1%97%D0%B2")).StatusCode
        );
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("", 200)]
    [InlineData("?q=", 200)]
    [InlineData("?q=x", 200)]
    [InlineData("?q=%20%20", 200)]
    [InlineData("?q=Kyiv&limit=0", 400)]
    [InlineData("?q=Kyiv&limit=11", 400)]
    [InlineData("?q=Kyiv&limit=abc", 400)]
    [InlineData("?q=Ky%0Aiv", 400)]
    public async Task QueryValidationNeverInvokesProvider(string query, int status)
    {
        using var handler = new GeocodingTestHandler(
            (_, _) => throw new InvalidOperationException("Must not call provider.")
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/api/locations/search" + query);
        Assert.Equal(status, (int)response.StatusCode);
        if (status == 200)
            Assert.Empty((await response.Content.ReadFromJsonAsync<LocationResponse[]>())!);
        else
            await AssertProblem(response, "validation_failed");
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task LongQueryIsRejectedAndMissingResultsIsSuccessfulEmptyArray()
    {
        using var handler = new GeocodingTestHandler(
            (_, _) => Task.FromResult(GeocodingTestHandler.Json("{\"generationtime_ms\":1}"))
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync("/api/locations/search?q=" + new string('a', 101))).StatusCode
        );
        Assert.Empty((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Unknown"))!);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(429, "{}", 503, "geocoding_rate_limited")]
    [InlineData(500, "upstream-secret", 503, "geocoding_unavailable")]
    [InlineData(302, "redirect-secret", 503, "geocoding_unavailable")]
    [InlineData(200, "not-json secret", 502, "geocoding_invalid_response")]
    [InlineData(200, "{\"results\":null}", 502, "geocoding_invalid_response")]
    [InlineData(200, "[]", 502, "geocoding_invalid_response")]
    [InlineData(
        200,
        "{\"results\":[{\"id\":1,\"name\":\"X\",\"latitude\":91,\"longitude\":1}]}",
        502,
        "geocoding_invalid_response"
    )]
    [InlineData(200, "{\"results\":[{\"id\":1,\"name\":\"X\",\"longitude\":1}]}", 502, "geocoding_invalid_response")]
    public async Task UpstreamFailuresAreSafeAndAreNotCached(int upstream, string body, int status, string code)
    {
        using var handler = new GeocodingTestHandler(
            (_, _) => Task.FromResult(GeocodingTestHandler.Json(body, (HttpStatusCode)upstream))
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.GetAsync("/api/locations/search?q=Kyiv");
            Assert.Equal(status, (int)response.StatusCode);
            await AssertProblem(response, code);
        }

        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task NetworkFailureAndTimeoutHaveDifferentProblemCodes()
    {
        foreach (var timeout in new[] { false, true })
        {
            using var handler = new GeocodingTestHandler(
                async (_, ct) =>
                {
                    if (timeout)
                        await Task.Delay(Timeout.Infinite, ct);
                    throw new HttpRequestException("upstream-secret");
                }
            );
            await using var factory = new ApplicationFactory(configure: handler.Configure);
            using var client = factory.CreateHttpsClient();
            using var response = await client.GetAsync("/api/locations/search?q=Kyiv");
            Assert.Equal(timeout ? 504 : 503, (int)response.StatusCode);
            await AssertProblem(response, timeout ? "geocoding_timeout" : "geocoding_unavailable");
        }
    }

    [Fact]
    public async Task CallerCancellationReachesHttpHandler()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new GeocodingTestHandler(
            async (_, ct) =>
            {
                entered.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    canceled.SetResult();
                    throw;
                }

                return GeocodingTestHandler.Json("{}");
            }
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        using var cancellation = new CancellationTokenSource();
        var pending = client.GetAsync("/api/locations/search?q=Kyiv", cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Windows Standard Time")]
    [InlineData("Invalid/Zone")]
    public async Task MissingOrInvalidTimeZoneStaysNull(string? zone)
    {
        var city = GeocodingTestHandler.City.Replace(
            "\"Europe/Kyiv\"",
            zone is null ? "null" : JsonSerializer.Serialize(zone)
        );
        using var handler = new GeocodingTestHandler(
            (_, _) => Task.FromResult(GeocodingTestHandler.Json($"{{\"results\":[{city}]}}"))
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        var result = await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv");
        Assert.Null(Assert.Single(result!).TimeZoneId);
    }

    [Fact]
    public async Task OversizedResponseWithoutContentLengthIsRejected()
    {
        using var handler = new GeocodingTestHandler(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StreamContent(
                            new NonSeekableStream(Encoding.UTF8.GetBytes(new string(' ', 1048577)))
                        ),
                    }
                )
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/api/locations/search?q=Kyiv");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        await AssertProblem(response, "geocoding_invalid_response");
    }

    [Fact]
    public async Task LocalRateLimitReturns429AndRetryAfter()
    {
        await using var factory = new ApplicationFactory(configure: services =>
            services.Configure<LocationEndpointOptions>(o => o.RequestsPerMinute = 2)
        );
        using var client = factory.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/locations/search")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/locations/search")).StatusCode);
        using var rejected = await client.GetAsync("/api/locations/search");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        await AssertProblem(rejected, "rate_limited");
    }

    [Fact]
    public async Task ResolveRequiresCsrfAndUnknownIdIs404RatherThanSqlFailure()
    {
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                Assert.Equal("/v1/get", request.RequestUri!.AbsolutePath);
                return Task.FromResult(
                    GeocodingTestHandler.Json(
                        "{\"error\":true,\"reason\":\"Location ID not found.\"}",
                        HttpStatusCode.BadRequest
                    )
                );
            }
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        var input = new
        {
            provider = "open-meteo",
            externalId = "2147483647"
        };
        using (var rejected = await client.PostAsJsonAsync("/api/locations/resolve", input))
        {
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            await AssertProblem(rejected, "csrf_invalid");
            Assert.Equal(0, handler.Calls);
        }

        await AddCsrf(client);
        using var notFound = await client.PostAsJsonAsync("/api/locations/resolve", input);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        await AssertProblem(notFound, "location_not_found");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"lat\":91,\"lon\":0}")]
    [InlineData("{\"lat\":0}")]
    [InlineData("{\"provider\":\"other\",\"externalId\":\"1\"}")]
    [InlineData("{\"provider\":\"open-meteo\",\"externalId\":\"1\",\"lat\":1,\"lon\":1}")]
    [InlineData("{\"lat\":\"NaN\",\"lon\":0}")]
    [InlineData("{malformed")]
    public async Task InvalidResolveDoesNotCallProvider(string json)
    {
        using var handler = new GeocodingTestHandler(
            (_, _) => throw new InvalidOperationException("Must not call provider.")
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        await AddCsrf(client);
        using var response = await client.PostAsync(
            "/api/locations/resolve",
            new StringContent(json, Encoding.UTF8, "application/json")
        );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertProblem(response, "validation_failed");
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task MissingSqlReturnsControlled503ForValidPoint()
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        await AddCsrf(client);
        using var response = await client.PostAsJsonAsync("/api/locations/resolve", new
        {
            lat = 50m,
            lon = 30m
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertProblem(response, "location_storage_unavailable");
    }

    internal static async Task AddCsrf(HttpClient client)
    {
        using var response = await client.GetAsync("/api/locations/csrf");
        Assert.True(response.Headers.CacheControl?.NoStore);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        var csrf = (await response.Content.ReadFromJsonAsync<CsrfResponse>())!;
        client.DefaultRequestHeaders.Remove(csrf.HeaderName);
        client.DefaultRequestHeaders.Add(csrf.HeaderName, csrf.RequestToken);
    }

    private static async Task AssertProblem(HttpResponseMessage response, string code)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("traceId").GetString()));
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
