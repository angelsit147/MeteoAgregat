using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Web.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MeteoAgregat.IntegrationTests;

public sealed class GeocodingUxTests
{
    [Fact]
    public async Task ClientAbortIsDiagnosedAsCancellationAndNextSearchStillWorks()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var handler = new GeocodingTestHandler(
            async (_, ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }

                return GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City}]}}");
            }
        );
        using var logs = new SearchLogs();
        await using var app = new ApplicationFactory(configure: s =>
        {
            handler.Configure(s);
            s.AddLogging(b => b.AddFilter("MeteoAgregat.Infrastructure.Geocoding", LogLevel.Debug).AddProvider(logs));
        });
        using var scope = app.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IGeocodingProvider>();
        using var canceled = new CancellationTokenSource();
        var pending = provider.SearchAsync("slow", 10, canceled.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Contains(logs.Entries, x => x.Text.Contains("client_canceled") && x.Level == LogLevel.Debug);
        Assert.DoesNotContain(logs.Entries, x => x.Level >= LogLevel.Warning);
        Assert.Single(await provider.SearchAsync("Kyiv", 10, CancellationToken.None));
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task CandidateLimitIsAppliedAfterRegionFilteringAndPreservesVillage()
    {
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                var count = int.Parse(request.RequestUri!.Query.Split("count=")[1].Split('&')[0]);
                var region = GeocodingTestHandler.City.Replace("PPLC", "ADM1");
                var village = GeocodingTestHandler
                    .City.Replace("703448", "7")
                    .Replace("Київ", "Мале село")
                    .Replace("PPLC", "PPL");
                return Task.FromResult(
                    GeocodingTestHandler.Json($"{{\"results\":[{region}{(count > 1 ? "," + village : "")}]}}")
                );
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var results = await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Мале&limit=1");
        Assert.Equal("Мале село", Assert.Single(results!).Name);
    }

    [Theory]
    [InlineData(429, "geocoding_rate_limited", 503)]
    [InlineData(502, "geocoding_unavailable", 503)]
    [InlineData(503, "geocoding_unavailable", 503)]
    [InlineData(504, "geocoding_unavailable", 503)]
    public async Task UpstreamErrorsDoNotPoisonFollowingSearch(int status, string code, int expected)
    {
        var calls = 0;
        using var handler = new GeocodingTestHandler(
            (_, _) =>
                Task.FromResult(
                    ++calls == 1
                        ? GeocodingTestHandler.Json("{}", (HttpStatusCode)status)
                        : GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City}]}}")
                )
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        using var failed = await client.GetAsync("/api/locations/search?q=Kyiv");
        Assert.Equal(expected, (int)failed.StatusCode);
        Assert.Equal(
            code,
            (await failed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString()
        );
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task PopulatedPlacesPrecedeDistrictsAndNamesakesAreNotMerged()
    {
        var district = GeocodingTestHandler.City.Replace("703448", "9").Replace("PPLC", "PPLX");
        var village = GeocodingTestHandler.City.Replace("703448", "7").Replace("PPLC", "PPL");
        var namesake = village.Replace("\"id\":7", "\"id\":8").Replace("Місто Київ", "Інша область");
        using var handler = new GeocodingTestHandler(
            (_, _) =>
                Task.FromResult(
                    GeocodingTestHandler.Json($"{{\"results\":[{district},{village},{namesake},{village}]}}")
                )
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var values = (await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!;
        Assert.Equal(new[] { "7", "8", "9" }, values.Select(x => x.ExternalId));
        Assert.Equal(values[0].Name, values[1].Name);
        Assert.NotEqual(values[0].AdminRegion, values[1].AdminRegion);
    }

    [Fact]
    public async Task TimeoutAndSlowSuccessRecoverWithoutRestartOrRetries()
    {
        var calls = 0;
        using var handler = new GeocodingTestHandler(
            async (_, ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    await Task.Delay(Timeout.Infinite, ct);
                else
                    await Task.Delay(30, ct);
                return GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City}]}}");
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        using var timeout = await client.GetAsync("/api/locations/search?q=Kyiv");
        Assert.Equal(HttpStatusCode.GatewayTimeout, timeout.StatusCode);
        Assert.Equal(
            "geocoding_timeout",
            (await timeout.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString()
        );
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task KestrelClientAbortThenHealthySearchDoesNotBecomeServerError()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var handler = new GeocodingTestHandler(
            async (_, ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        canceled.TrySetResult();
                        throw;
                    }
                }

                return GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City}]}}");
            }
        );
        using var logs = new SearchLogs();
        await using var app = new ApplicationFactory(configure: services =>
        {
            handler.Configure(services);
            services.AddLogging(b => b.AddFilter("MeteoAgregat", LogLevel.Debug).AddProvider(logs));
        });
        app.UseKestrel(o => o.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps()));
        app.StartServer();
        var address = app
            .Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();
        using var client = new HttpClient(
            new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            }
        )
        {
            BaseAddress = new(address.Replace("127.0.0.1", "localhost")),
        };
        using var abort = new CancellationTokenSource();
        var pending = client.GetAsync("/api/locations/search?q=slow", abort.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
        Assert.DoesNotContain(logs.Entries, x => x.Level >= LogLevel.Warning);
        Assert.Contains(logs.Entries, x => x.Text.Contains("client_canceled"));
    }

    internal sealed class SearchLogs : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = new();

        public ILogger CreateLogger(string category) => new Sink(Entries, category);

        public void Dispose()
        {
        }

        private sealed class Sink(ConcurrentQueue<(LogLevel, string)> entries, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel level) => true;

            public void Log<TState>(
                LogLevel level,
                EventId id,
                TState state,
                Exception? error,
                Func<TState, Exception?, string> format
            )
            {
                if (
                    category.Contains("Geocoding")
                    || category.Contains("RequestLogging")
                    || category.Contains("ApiExceptionHandler")
                )
                    entries.Enqueue((level, format(state, error)));
            }
        }
    }
}
