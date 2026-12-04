using System.Net;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Web.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;

namespace MeteoAgregat.IntegrationTests.Browser;

public sealed class BrowserFactAttribute : FactAttribute
{
    public BrowserFactAttribute()
    {
        if (
            Environment.GetEnvironmentVariable("METEO_RUN_BROWSER_TESTS") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING"))
        )
            Skip = "Browser E2E requires METEO_RUN_BROWSER_TESTS=1 and isolated SQL fixture access.";
    }
}

public sealed class BrowserTheoryAttribute : TheoryAttribute
{
    public BrowserTheoryAttribute()
    {
        if (
            Environment.GetEnvironmentVariable("METEO_RUN_BROWSER_TESTS") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING"))
        )
            Skip = "Browser E2E requires METEO_RUN_BROWSER_TESTS=1 and isolated SQL fixture access.";
    }
}

public sealed class BrowserMailbox : IEmailSender
{
    public Uri? Link
    {
        get; private set;
    }
    public TaskCompletionSource<Uri> Delivered
    {
        get; private set;
    } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Reset()
    {
        Link = null;
        Delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Task SendResetAsync(string recipient, Uri link, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Link = link;
        Delivered.TrySetResult(link);
        return Task.CompletedTask;
    }
}

public sealed class BrowserFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset Now = new(2026, 11, 13, 7, 10, 0, TimeSpan.Zero);

    public FakeTimeProvider Clock { get; private set; } = new(Now);
    public SqlServerFixture Sql { get; } = new();
    public BrowserMailbox Mail { get; } = new();
    public ApplicationFactory App { get; private set; } = null!;
    public string BaseUrl { get; private set; } = "";
    public IBrowser Browser { get; private set; } = null!;
    public string Mode { get; set; } = "normal";

    public int ProviderCalls;
    private IPlaywright? playwright;
    private string causalId = Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        if (
            Environment.GetEnvironmentVariable("METEO_RUN_BROWSER_TESTS") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING"))
        )
            return;
        await Sql.InitializeAsync();
        StartApp();
        playwright = await Playwright.CreateAsync();
        Browser = BrowserCoverage.Wrap(await playwright.Chromium.LaunchAsync(
            new()
            {
                Headless = true,
                Channel = Environment.GetEnvironmentVariable("METEO_BROWSER_CHANNEL") ?? "msedge"
            }
        ));
    }

    private void StartApp(Action<IServiceCollection>? configure = null)
    {
        App = new(Sql.ConnectionString, configure: services =>
        {
            if (CausalTrace.Enabled)
            {
                services.AddHttpContextAccessor();
                services.AddSingleton<IStartupFilter, CausalStartupFilter>();
                services.AddDbContext<MeteoAgregat.Infrastructure.Persistence.MeteoDbContext>(options =>
                    options.AddInterceptors(
                        new CausalSqlInterceptor(new Microsoft.AspNetCore.Http.HttpContextAccessor())
                    )
                );
            }
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IEmailSender>(Mail);
            services.AddSingleton<IGeocodingProvider, BrowserGeocoder>();
            services.RemoveAll<IReverseGeocodingProvider>();
            services.AddSingleton<IReverseGeocodingProvider, BrowserReverseGeocoder>();
            services.RemoveAll<IWeatherProvider>();
            foreach (var id in Enum.GetValues<WeatherProviderId>())
                services.AddSingleton<IWeatherProvider>(new FixtureProvider(id, this));
            services.Configure<AccountOptions>(o =>
            {
                o.RegisterPerMinute =
                    o.LoginPerMinute =
                    o.ForgotPerMinute =
                    o.ResetPerMinute =
                    o.ActivityPerMinute =
                    o.DeletePerMinute =
                        120;
            });
            services.Configure<LocationEndpointOptions>(o => o.RequestsPerMinute = 300);
            services.Configure<ForecastEndpointOptions>(o => o.RequestsPerMinute = 120);
            services.Configure<ForecastCacheOptions>(o => o.StoreTimeoutMilliseconds = 2000);
            configure?.Invoke(services);
        });
        App.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps()));
        App.StartServer();
        BaseUrl = App
            .Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.Single(x => x.StartsWith("https://", StringComparison.Ordinal))
            .Replace("127.0.0.1", "localhost");
        App.Services.GetRequiredService<IOptions<AccountOptions>>().Value.ResetOrigin = BaseUrl;
    }

    public async Task<IBrowserContext> Context(int width = 1920, string zone = "Europe/Kyiv")
    {
        var context = await Browser.NewContextAsync(
            new()
            {
                IgnoreHTTPSErrors = true,
                BaseURL = BaseUrl,
                ViewportSize = new()
                {
                    Width = width,
                    Height = 1080
                },
                Locale = "uk-UA",
                TimezoneId = zone,
                ReducedMotion = ReducedMotion.Reduce,
                ExtraHTTPHeaders = CausalTrace.Enabled
                    ? new Dictionary<string, string> { [CausalTrace.Header] = causalId }
                    : null,
            }
        );
        if (CausalTrace.Enabled)
        {
            var id = causalId;
            context.Page += (_, page) => CausalTrace.Page(page, id);
        }
        return context;
    }

    internal async Task<IBrowserContext> PersistentContext(string directory) =>
        await BrowserCoverage.WrapContext(await playwright!.Chromium.LaunchPersistentContextAsync(
            directory,
            new()
            {
                Headless = true,
                Channel = Environment.GetEnvironmentVariable("METEO_BROWSER_CHANNEL") ?? "msedge",
                IgnoreHTTPSErrors = true,
                BaseURL = BaseUrl,
                Locale = "uk-UA",
            }
        ));

    public async Task Reset(
        DateTimeOffset? at = null,
        Action<IServiceCollection>? configure = null,
        [System.Runtime.CompilerServices.CallerMemberName] string test = ""
    )
    {
        causalId = Guid.NewGuid().ToString("N");
        CausalTrace.Current.Value = causalId;
        CausalTrace.Write(
            "case.begin",
            new
            {
                id = causalId,
                test,
                database = Sql.DatabaseName,
                contexts = Browser.Contexts.Count,
            }
        );
        await SqlFixtureTrace.Step(Sql.DatabaseName, test, "StopWeb", async () => await App.DisposeAsync());
        Clock = new(at ?? Now);
        Mode = "normal";
        Mail.Reset();
        ProviderCalls = 0;
        await using (var db = Sql.CreateContext())
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var stage = "OpenResetConnection";
            try
            {
                await SqlFixtureTrace.Step(Sql.DatabaseName, test, "OpenResetConnection", () =>
                    db.Database.OpenConnectionAsync()
                );
                stage = "Users";
                await SqlFixtureTrace.Step(Sql.DatabaseName, test, "DeleteUsers", async () =>
                {
                    await db.Users.ExecuteDeleteAsync();
                });
                stage = "ForecastSnapshots";
                await SqlFixtureTrace.Step(Sql.DatabaseName, test, "DeleteSnapshots", async () =>
                {
                    var deleting = db.ForecastSnapshots.ExecuteDeleteAsync();
                    if (await Task.WhenAny(deleting, Task.Delay(250)) != deleting)
                        await SqlFixtureTrace.Sample(Sql.ConnectionString, Sql.DatabaseId);
                    await deleting;
                });
                stage = "ProviderResponses";
                await db.ProviderResponses.ExecuteDeleteAsync();
                stage = "Locations";
                await db.Locations.ExecuteDeleteAsync();
            }
            catch (Microsoft.Data.SqlClient.SqlException error)
            {
                Console.Error.WriteLine(
                    $"SQL_RESET test={test} stage={stage} database={db.Database.GetDbConnection().Database} error={error.Number} elapsedMs={started.ElapsedMilliseconds}"
                );
                await SqlFixtureTrace.Sample(Sql.ConnectionString, Sql.DatabaseId);
                throw;
            }

            await SqlFixtureTrace.Step(Sql.DatabaseName, test, "CloseResetConnection", () =>
                db.Database.CloseConnectionAsync()
            );
        }

        await SqlFixtureTrace.Step(Sql.DatabaseName, test, "StartWeb", () =>
        {
            StartApp(configure);
            return Task.CompletedTask;
        });
    }

    public async Task DisposeAsync()
    {
        try
        {
            try
            {
                if (Browser is not null)
                    await Browser.DisposeAsync();
            }
            finally
            {
                playwright?.Dispose();
                if (App is not null)
                    await App.DisposeAsync();
            }
        }
        finally
        {
            await Sql.DisposeAsync();
        }
    }

    public static string ScreenshotPath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MeteoAgregat.sln")))
            dir = dir.Parent;
        var configured = Environment.GetEnvironmentVariable("METEO_BROWSER_SCREENSHOT_DIRECTORY");
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(dir?.FullName ?? Path.GetTempPath(), ".local", "stage910-usability-browser")
            : Path.GetFullPath(configured);
        Directory.CreateDirectory(path);
        return Path.Combine(path, file);
    }

    private sealed class FixtureProvider(WeatherProviderId id, BrowserFixture fixture) : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities =>
            new(
                Enum.GetValues<WeatherMetric>().ToHashSet(),
                false,
                true,
                5,
                "test-only natural grid",
                id.ToString(),
                "https://example.invalid/"
            );

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken token)
        {
            Interlocked.Increment(ref fixture.ProviderCalls);
            token.ThrowIfCancellationRequested();
            if (fixture.Mode == "unavailable" || fixture.Mode == "degraded" && id != WeatherProviderId.OpenMeteo)
                return Task.FromResult(ProviderResult.Fail(id, ProviderFailure.UpstreamUnavailable));
            var zone = request.Coordinates.Longitude < -30 ? "America/New_York" : "Europe/Kyiv";
            var location = new LocationRef(
                Guid.Empty,
                new(null, null, null, null, null, null, request.Coordinates, zone)
            );
            var at = fixture.Clock.GetUtcNow();
            var grid = TimeAligner.CreateGrid(location, [], at);
            var points = grid
                .Slots.Where((_, i) => !(fixture.Mode == "partial" && i == 0))
                .Select(
                    (t, index) =>
                        new NormalizedForecastPoint(
                            t,
                            10 + (int)id * 2 + index % 8,
                            9 + (int)id,
                            4.5,
                            62,
                            35,
                            1013,
                            12000,
                            index % 4 == 0 ? WeatherCondition.Clear
                                : index % 4 == 1 ? WeatherCondition.PartlyCloudy
                                : WeatherCondition.Cloudy,
                            index % 8 < 5,
                            "test",
                            Enum.GetValues<WeatherMetric>()
                                .ToDictionary(
                                    x => x,
                                    x =>
                                        fixture.Mode == "lowerbound" && x == WeatherMetric.Visibility
                                            ? MetricQuality.LowerBound
                                            : MetricQuality.Available
                                )
                        )
                )
                .ToArray();
            if (
                fixture.Mode is "full-models" or "model-gaps"
                && id is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi
            )
            {
                var localDate = DateOnly.FromDateTime(
                    TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime
                );
                var past = TimeAligner
                    .LocalDaySlots(localDate, TimeZoneInfo.FindSystemTimeZoneById(zone))
                    .Select(t => t.ToUniversalTime())
                    .Where(t => t < at)
                    .Where(
                        (t, index) =>
                            (index % 2 == 0 ? WeatherProviderId.OpenMeteo : WeatherProviderId.WeatherApi) == id
                    )
                    .Where(t => fixture.Mode != "model-gaps" || t.Hour == 12)
                    .Select(
                        (t, index) =>
                            points[0] with
                            {
                                ValidAtUtc = t,
                                TemperatureC = 2 + t.Hour,
                                Condition = t.Hour % 2 == 0 ? WeatherCondition.Rain : WeatherCondition.Clear,
                            }
                    );
                points = [.. points, .. past];
            }

            if (fixture.Mode == "model-gaps")
                points = points.Where(p => p.ValidAtUtc < at || p.ValidAtUtc.Date > at.Date).ToArray();
            if (fixture.Mode == "today-model" && id == WeatherProviderId.OpenMeteo)
            {
                var firstSlot = points[0].ValidAtUtc;
                var pastSlot = firstSlot.AddHours(-3);
                var quality = points[0].Quality.ToDictionary();
                quality[WeatherMetric.Visibility] = MetricQuality.Missing;
                points =
                [
                    .. points,
                    points[0] with
                    {
                        ValidAtUtc = pastSlot,
                        TemperatureC = 3,
                        Quality = quality,
                        Precipitation = new(
                            id,
                            PrecipitationEvent.AnyPrecipitation,
                            17,
                            MetricQuality.Available,
                            pastSlot.AddHours(-1),
                            pastSlot
                        ),
                    },
                    points[0] with
                    {
                        ValidAtUtc = firstSlot.AddHours(1),
                        Precipitation = new(
                            id,
                            PrecipitationEvent.AnyPrecipitation,
                            42,
                            MetricQuality.Available,
                            firstSlot,
                            firstSlot.AddHours(1)
                        ),
                    },
                ];
            }

            var solar = new List<SolarDay>();
            if (fixture.Mode.StartsWith("solar", StringComparison.Ordinal))
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
                var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, tz).DateTime);
                DateTimeOffset LocalAt(DateOnly d, TimeOnly t)
                {
                    var local = d.ToDateTime(t);
                    return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
                }

                var summer = date.Month == 7;
                var rise = summer ? new TimeOnly(5, 0) : new TimeOnly(7, 25);
                var set = summer ? new TimeOnly(21, 0) : new TimeOnly(16, 15);
                if (id is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi)
                {
                    var past = TimeAligner
                        .LocalDaySlots(date, tz)
                        .Select(t => t.ToUniversalTime())
                        .Where(t => t < at)
                        .Select(t =>
                            points[0] with
                            {
                                ValidAtUtc = t,
                                TemperatureC = id == WeatherProviderId.OpenMeteo ? 8 : 12,
                                Precipitation =
                                    id == WeatherProviderId.OpenMeteo
                                        ? new(
                                            id,
                                            PrecipitationEvent.AnyPrecipitation,
                                            25,
                                            MetricQuality.Available,
                                            t.AddHours(-1),
                                            t
                                        )
                                        : new(
                                            id,
                                            PrecipitationEvent.Rain,
                                            75,
                                            MetricQuality.Available,
                                            t,
                                            t.AddHours(1)
                                        ),
                            }
                        );
                    points = [.. points, .. past];
                    if (
                        fixture.Mode != "solar-missing"
                        && (id != WeatherProviderId.OpenMeteo || fixture.Mode != "solar-fallback")
                    )
                        solar.AddRange(
                            Enumerable
                                .Range(0, id == WeatherProviderId.OpenMeteo ? 5 : 3)
                                .Select(i => new SolarDay(
                                    date.AddDays(i),
                                    LocalAt(date.AddDays(i), rise),
                                    LocalAt(date.AddDays(i), set),
                                    id,
                                    request.Coordinates,
                                    zone
                                ))
                        );
                }

                points = points
                    .Select(p =>
                        p with
                        {
                            Condition = WeatherCondition.Clear,
                            IsDay =
                                p.ValidAtUtc
                                    >= LocalAt(
                                        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.ValidAtUtc, tz).DateTime),
                                        rise
                                    )
                                && p.ValidAtUtc
                                    < LocalAt(
                                        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.ValidAtUtc, tz).DateTime),
                                        set
                                    ),
                        }
                    )
                    .ToArray();
            }

            return Task.FromResult(
                new ProviderResult(
                    id,
                    ProviderStatus.Success,
                    ProviderFailure.None,
                    new(
                        id,
                        request.Coordinates,
                        null,
                        zone,
                        new(at, at, at, at.AddHours(3), null, WeatherTransport.Download, 200),
                        Capabilities,
                        points,
                        [],
                        new Dictionary<string, int>()
                    )
                    {
                        SolarDays = solar,
                    },
                    200
                )
            );
        }
    }
}

public sealed class BrowserGeocoder : IGeocodingProvider
{
    private static LocationCandidate City(
        string id,
        string name,
        decimal lat,
        decimal lon,
        string zone = "Europe/Kyiv"
    ) => new("open-meteo", id, name, "Тестовий регіон", "Україна", "UA", new(lat, lon), zone);

    public static readonly LocationCandidate Kyiv = City("703448", "Київ", 50.4546m, 30.5238m);
    public static readonly LocationCandidate Zhytomyr = City("686967", "Житомир", 50.2547m, 28.6587m);
    public static readonly LocationCandidate Lviv = City("702550", "Львів", 49.84m, 24.03m);
    public static readonly LocationCandidate London = new(
        "open-meteo",
        "2643743",
        "London",
        "England",
        "United Kingdom",
        "GB",
        new(51.5085m, -0.1257m),
        "Europe/London"
    );
    public static readonly LocationCandidate Berlin = new(
        "open-meteo",
        "2950159",
        "Berlin",
        "Berlin",
        "Germany",
        "DE",
        new(52.5244m, 13.4105m),
        "Europe/Berlin"
    );

    public Task<LocationCandidate?> GetAsync(string externalId, CancellationToken token) =>
        Task.FromResult<LocationCandidate?>(
            externalId == Kyiv.ExternalId ? Kyiv
            : externalId == Lviv.ExternalId ? Lviv
            : externalId == Zhytomyr.ExternalId ? Zhytomyr
            : externalId == London.ExternalId ? London
            : externalId == Berlin.ExternalId ? Berlin
            : externalId == "1" ? City("1", "Springfield Illinois", 39.78m, -89.64m, "America/New_York")
            : externalId == "2" ? City("2", "Springfield Missouri", 37.2m, -93.29m, "America/New_York")
            : City(externalId, "Місто " + externalId, 39 + int.Parse(externalId) % 5, 30)
        );

    public async Task<IReadOnlyList<LocationCandidate>> SearchAsync(string query, int limit, CancellationToken token)
    {
        if (query.Equals("slow", StringComparison.OrdinalIgnoreCase))
            await Task.Delay(1200, token);
        if (query.Equals("error", StringComparison.OrdinalIgnoreCase))
            throw new LocationException(LocationError.GeocodingUnavailable);
        return query.StartsWith("Жит", StringComparison.OrdinalIgnoreCase) ? [Zhytomyr]
            : query.Contains("ки", StringComparison.OrdinalIgnoreCase)
            || query.Contains("ky", StringComparison.OrdinalIgnoreCase)
                ? [Kyiv]
            : query.Contains("ль", StringComparison.OrdinalIgnoreCase)
            || query.Contains("lv", StringComparison.OrdinalIgnoreCase)
                ? [Lviv]
            : query.StartsWith("Lon", StringComparison.OrdinalIgnoreCase) ? [London]
            : query.StartsWith("Berl", StringComparison.OrdinalIgnoreCase) ? [Berlin]
            : query.Contains("spring", StringComparison.OrdinalIgnoreCase)
                ?
                [
                    City("1", "Springfield Illinois", 39.78m, -89.64m, "America/New_York"),
                    City("2", "Springfield Missouri", 37.2m, -93.29m, "America/New_York"),
                ]
            : query.StartsWith("City", StringComparison.OrdinalIgnoreCase)
                ? [City("" + (100 + query.Length), query, 40 + query.Length % 8, 30)]
            : [];
    }
}
