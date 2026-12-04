using System.Collections.Concurrent;
using System.Net;
using System.Text;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure;
using MeteoAgregat.Infrastructure.WeatherProviders;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

internal sealed class WeatherHarness : IAsyncDisposable
{
    public const string TestKey = "fixture-only-key-never-a-real-api-key";

    public const string TestUserAgent = "MeteoAgregat.Tests/0.1 (https://www.met.no/)";
    public static readonly WeatherRequest Request = new(new Coordinates(50.4546m, 30.5238m));

    public FakeTimeProvider Clock
    {
        get;
    }
    public WeatherHandler Handler
    {
        get;
    }
    public LogCapture Logs { get; } = new();
    public ServiceProvider Services
    {
        get;
    }

    public WeatherHarness(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? send = null,
        FakeTimeProvider? clock = null,
        string? connection = null,
        IMetResponseStore? store = null,
        Action<IServiceCollection>? configure = null
    )
    {
        Clock = clock ?? new FakeTimeProvider(WeatherFixtures.Now);
        Handler = new(send ?? ((r, _) => Task.FromResult(Response(WeatherFixtures.For(Id(r)), Clock.GetUtcNow()))));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:MeteoAgregat"] = connection ?? string.Empty,
                    ["WeatherProviders:OpenWeather:ApiKey"] = TestKey,
                    ["WeatherProviders:WeatherApi:ApiKey"] = TestKey,
                    ["WeatherProviders:MetNorway:UserAgent"] = TestUserAgent,
                }
            )
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(b => b.AddProvider(Logs).SetMinimumLevel(LogLevel.Information));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostApplicationLifetime, TestLifetime>();
        services.AddInfrastructure(configuration);

        services.AddSingleton<IOptions<WeatherHttpOptions>>(
            Options.Create(
                new WeatherHttpOptions
                {
                    OpenMeteoIntervalMs = 0,
                    OpenWeatherIntervalMs = 0,
                    MetNorwayIntervalMs = 0,
                    WeatherApiIntervalMs = 0,
                    BackoffJitterMs = 0,
                }
            )
        );
        if (store is not null || connection is null)
            services.AddSingleton<IMetResponseStore>(store ?? new ControlledMetStore());
        services.AddHttpClient<OpenMeteoProvider>().ConfigurePrimaryHttpMessageHandler(() => Handler);
        services.AddHttpClient<OpenWeatherProvider>().ConfigurePrimaryHttpMessageHandler(() => Handler);
        services.AddHttpClient<MetNorwayProvider>().ConfigurePrimaryHttpMessageHandler(() => Handler);
        services.AddHttpClient<WeatherApiProvider>().ConfigurePrimaryHttpMessageHandler(() => Handler);
        configure?.Invoke(services);
        Services = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }
        );
    }

    public IWeatherProvider Provider(WeatherProviderId id) =>
        Services.GetServices<IWeatherProvider>().Single(p => p.Id == id);

    public ValueTask DisposeAsync() => Services.DisposeAsync();

    private sealed class TestLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    public static WeatherProviderId Id(HttpRequestMessage request) =>
        request.RequestUri!.Host switch
        {
            "api.open-meteo.com" => WeatherProviderId.OpenMeteo,
            "api.openweathermap.org" => WeatherProviderId.OpenWeather,
            "api.met.no" => WeatherProviderId.MetNorway,
            "api.weatherapi.com" => WeatherProviderId.WeatherApi,
            _ => throw new InvalidOperationException("Unexpected HTTP destination in deterministic tests."),
        };

    public static HttpResponseMessage Response(
        byte[] body,
        DateTimeOffset now,
        int status = 200,
        bool cacheHeaders = true
    )
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(body) };
        response.Content.Headers.ContentType = new("application/json");
        if (cacheHeaders)
        {
            response.Headers.Date = now;
            response.Content.Headers.Expires = now.AddHours(1);
            response.Content.Headers.TryAddWithoutValidation("Last-Modified", now.AddHours(-1).ToString("r"));
        }

        return response;
    }
}

internal sealed class WeatherHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    : HttpMessageHandler
{
    private int calls;

    public int Calls => calls;

    public ConcurrentQueue<(Uri Uri, string UserAgent, string? Conditional)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal("https", request.RequestUri!.Scheme);
        Interlocked.Increment(ref calls);
        Requests.Enqueue(
            (
                request.RequestUri,
                request.Headers.UserAgent.ToString(),
                request.Headers.TryGetValues("If-Modified-Since", out var v) ? Assert.Single(v) : null
            )
        );
        return send(request, cancellationToken);
    }
}

internal sealed class ControlledMetStore : IMetResponseStore
{
    public Dictionary<MetCacheKey, MetCacheEntry> Entries { get; } = [];
    public bool FailReads
    {
        get; set;
    }
    public bool FailWrites
    {
        get; set;
    }

    public int Writes;

    public Task<MetCacheEntry?> ReadAsync(MetCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailReads)
            throw new MetCacheStoreException();
        return Task.FromResult(Entries.GetValueOrDefault(key));
    }

    public Task SaveAsync(MetCacheEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Writes++;
        if (FailWrites)
            throw new MetCacheStoreException();
        Entries[entry.Key] = entry with
        {
            Persisted = true
        };
        return Task.CompletedTask;
    }
}

internal sealed class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Sink(Lines);

    public void Dispose()
    {
    }

    private sealed class Sink(ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => lines.Enqueue(formatter(state, exception));
    }
}
