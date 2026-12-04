using System.Data.Common;
using System.Net;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using MeteoAgregat.IntegrationTests.Weather;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class ForecastCacheSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = ForecastsHttpTests.Now;
    private static readonly LocationRef Location = ForecastsHttpTests.Kyiv;

    private sealed class Counter
    {
        public int Calls;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource? Hold;
        public bool Fail;

        public async Task<ProviderResult> Get(WeatherProviderId id, CancellationToken token)
        {
            if (Interlocked.Increment(ref Calls) == 4)
                Started.TrySetResult();
            if (Hold is not null)
                await Hold.Task.WaitAsync(token);
            return Fail ? ProviderResult.Fail(id, ProviderFailure.UpstreamUnavailable) : Fixture(id);
        }
    }

    private sealed class Provider(WeatherProviderId id, Counter counter) : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities => Fixture(id).Forecast!.Capabilities;

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken token) =>
            counter.Get(id, token);
    }

    private sealed class Reader(string? zone = "Europe/Kyiv") : IConfirmedLocationReader
    {
        public Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken token) =>
            Task.FromResult<LocationRef?>(
                Location with
                {
                    LocationId = id,
                    Location = Location.Location with
                    {
                        TimeZoneId = zone,
                        Name = id == Location.LocationId ? "Київ" : "Назва іншої локації",
                    },
                }
            );
    }

    private static ProviderResult Fixture(WeatherProviderId id)
    {
        var result = ForecastsHttpTests.Fixture(id);
        return result with
        {
            Forecast = result.Forecast! with
            {
                Source = result.Forecast.Source with
                {
                    HttpExpiresAtUtc = id == WeatherProviderId.MetNorway ? Now.AddHours(5) : null,
                },
            },
        };
    }

    private static ForecastPacket Packet(DateTimeOffset? start = null, double shift = 0)
    {
        var norm = new WeatherNormalizer(new());
        var at = start ?? Now;
        var results = Enum.GetValues<WeatherProviderId>()
            .Select(id =>
            {
                var result = Fixture(id);
                return result with
                {
                    Forecast = result.Forecast! with
                    {
                        Source = result.Forecast.Source with
                        {
                            DownloadedAtUtc = at,
                            ValidatedAtUtc = at,
                            HttpExpiresAtUtc = id == WeatherProviderId.MetNorway ? at.AddHours(5) : null,
                        },
                        Points = TimeAligner.CreateGrid(Location, [], at)
                            .Slots.Select(t =>
                                result.Forecast.Points[0] with
                                {
                                    ValidAtUtc = t,
                                    TemperatureC = result.Forecast.Points[0].TemperatureC + shift,
                                }
                            )
                            .ToArray(),
                    },
                };
            })
            .ToArray();
        return new ConsensusCalculator(norm, new(norm)).Calculate(Location, results, at, at);
    }

    private ApplicationFactory App(
        Counter? counter = null,
        FakeTimeProvider? clock = null,
        Action<IServiceCollection>? configure = null,
        bool sqlLocation = false,
        string? connection = null
    ) => new(connection ?? sql.ConnectionString, configure: services =>
        {
            ForecastsHttpTests.Configure(services);
            services.AddSingleton<TimeProvider>(clock ?? new FakeTimeProvider(Now));
            services.Configure<ForecastCacheOptions>(o =>
            {
                o.Enabled = true;
                o.StoreTimeoutMilliseconds = 2000;
            });
            services.RemoveAll<IWeatherProvider>();
            foreach (var id in Enum.GetValues<WeatherProviderId>())
                services.AddSingleton<IWeatherProvider>(new Provider(id, counter ?? new Counter()));
            if (!sqlLocation)
                services.AddSingleton<IConfirmedLocationReader>(new Reader());
            configure?.Invoke(services);
        });

    private async Task Reset()
    {
        await using var db = sql.CreateContext();
        await db.ForecastSnapshots.ExecuteDeleteAsync();
        await db.ProviderResponses.ExecuteDeleteAsync();
    }

    private static async Task<ForecastPacket> Get(
        ApplicationFactory app,
        Guid? id = null,
        CancellationToken token = default
    )
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope
            .ServiceProvider.GetRequiredService<IForecastService>()
            .GetAsync(id ?? Location.LocationId, token);
    }

    private static ForecastCacheKey Key(ApplicationFactory app, ForecastPacket p) =>
        app
            .Services.GetRequiredService<ForecastCacheKeyFactory>()
            .Create(p.Location.Location.Coordinates, p.Range.Zone.Id, p.AggregatedAtUtc);

    [SqlServerFact]
    public async Task MissHitAndRestartUseOneStoredPacketWithoutProviderCalls()
    {
        await Reset();
        var counter = new Counter();
        ForecastPacket first;
        await using (var app = App(counter))
        {
            first = await Get(app);
            Assert.False(first.CacheHit);
            Assert.True(first.CachePersisted);
            Assert.Equal(4, counter.Calls);
            var hit = await Get(app);
            Assert.True(hit.CacheHit);
            Assert.Equal(4, counter.Calls);
            Assert.Equal(first.ExpiresAtUtc, hit.ExpiresAtUtc);
            Assert.Equal(first.CollectionStartedAtUtc, hit.CollectionStartedAtUtc);
            Assert.Equal(first.AggregatedAtUtc, hit.AggregatedAtUtc);
            Assert.Equal(JsonSerializer.Serialize(first.Points), JsonSerializer.Serialize(hit.Points));
            Assert.Equal(
                JsonSerializer.Serialize(first.ProviderResults),
                JsonSerializer.Serialize(hit.ProviderResults)
            );
        }

        await using var restarted = App(counter);
        Assert.True((await Get(restarted)).CacheHit);
        Assert.Equal(4, counter.Calls);
        await using var db = sql.CreateContext();
        Assert.Equal(1, await db.ForecastSnapshots.CountAsync());
        Assert.Equal(first.Points.Count, await db.ForecastPoints.CountAsync());
    }

    [SqlServerFact]
    public async Task ConfirmedSqlLocationAndHttpDtoKeepHonestCacheMetadataAndNoStore()
    {
        await Reset();
        await using var db = sql.CreateContext();
        var location = new Location
        {
            Latitude = 50.4546m,
            Longitude = 30.5238m,
            CoordinateKey = "50.4546,30.5238",
            Name = "Київ",
            TimeZoneId = "Europe/Kyiv",
            CreatedAtUtc = Now,
        };
        db.Locations.Add(location);
        await db.SaveChangesAsync();
        var counter = new Counter();
        var clock = new FakeTimeProvider(Now);
        await using var app = App(counter, clock, sqlLocation: true);
        using var client = app.CreateHttpsClient();
        using var first = await client.GetAsync("/api/forecasts?locationId=" + location.Id);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl!.NoStore);
        using var a = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        clock.Advance(TimeSpan.FromSeconds(1));
        using var hit = await client.GetAsync("/api/forecasts?locationId=" + location.Id);
        using var b = JsonDocument.Parse(await hit.Content.ReadAsStringAsync());
        Assert.False(a.RootElement.GetProperty("cacheHit").GetBoolean());
        Assert.True(b.RootElement.GetProperty("cacheHit").GetBoolean());
        Assert.True(b.RootElement.GetProperty("cachePersisted").GetBoolean());
        Assert.Equal(
            a.RootElement.GetProperty("aggregatedAtUtc").GetDateTimeOffset(),
            b.RootElement.GetProperty("aggregatedAtUtc").GetDateTimeOffset()
        );
        Assert.Equal(
            a.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset(),
            b.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset()
        );
        Assert.True(
            b.RootElement.GetProperty("servedAtUtc").GetDateTimeOffset()
                > a.RootElement.GetProperty("servedAtUtc").GetDateTimeOffset()
        );
        Assert.Equal(4, counter.Calls);
    }

    [SqlServerFact]
    public async Task HundredSameKeyRequestsPersistExactlyOneRefreshAndAliasesGetOwnMetadata()
    {
        await Reset();
        var counter = new Counter { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var app = App(counter);
        var requests = Enumerable.Range(0, 100).Select(_ => Get(app)).ToArray();
        await counter.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        counter.Hold.SetResult();
        var packets = await Task.WhenAll(requests);
        Assert.Equal(4, counter.Calls);
        Assert.All(packets, p => Assert.True(p.CachePersisted));
        Assert.Single(packets.Select(x => x.AggregatedAtUtc).Distinct());
        var aliasId = Guid.NewGuid();
        var alias = await Get(app, aliasId);
        Assert.True(alias.CacheHit);
        Assert.Equal(aliasId, alias.Location.LocationId);
        Assert.Equal("Назва іншої локації", alias.Location.Location.Name);
        await using var db = sql.CreateContext();
        Assert.Equal(1, await db.ForecastSnapshots.CountAsync());
        Assert.Equal(0, app.Services.GetRequiredService<ForecastRefreshCoordinator>().ActiveCount);
    }

    [SqlServerFact]
    public async Task ValidCacheWorksDuringCompleteProviderFailureAndExpiredCacheCannotBecomeStaleSuccess()
    {
        await Reset();
        var counter = new Counter();
        var clock = new FakeTimeProvider(Now);
        await using var app = App(counter, clock);
        await Get(app);
        counter.Fail = true;
        Assert.True((await Get(app)).CacheHit);
        Assert.Equal(4, counter.Calls);
        clock.Advance(TimeSpan.FromHours(1));
        var error = await Assert.ThrowsAsync<ForecastException>(() => Get(app));
        Assert.Equal(ForecastError.Unavailable, error.Error);
        Assert.Equal(8, counter.Calls);
        clock.Advance(TimeSpan.FromSeconds(2));
        counter.Fail = false;

        var retry = await Get(app);
        Assert.False(retry.CacheHit);
        Assert.True(retry.CachePersisted);
    }

    [SqlServerFact]
    public async Task ReaderSeesWholeOldOrWholeNewPackageDuringRepeatedReplacement()
    {
        await Reset();
        await using var app = App();
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet();
        var key = Key(app, p);
        var entry = new StoredForecast(p, Now.AddHours(1));
        var newer = new StoredForecast(Packet(shift: 10), Now.AddHours(1));
        var possible = new[] { JsonSerializer.Serialize(p.Points), JsonSerializer.Serialize(newer.Packet.Points) };
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, entry, default));

        async Task ReplaceAsync()
        {
            for (var i = 0; i < 8; i++)
                Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, i % 2 == 0 ? newer : entry, default));
        }

        var writes = ReplaceAsync();
        var reads = Enumerable
            .Range(0, 3)
            .Select(async _ =>
            {
                for (var i = 0; i < 8; i++)
                {
                    var row = await store.ReadAsync(key, default);
                    Assert.NotNull(row);
                    Assert.Equal(p.Points.Count, row.Packet.Points.Count);
                    Assert.Contains(JsonSerializer.Serialize(row.Packet.Points), possible);
                }
            })
            .ToArray();
        await Task.WhenAll(reads.Append(writes));
    }

    private sealed class Faults : SaveChangesInterceptor
    {
        public bool StaleRowVersion;
        public bool FailAfterChildrenAdded;
        public CancellationTokenSource? CancelAfterChildrenAdded;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken token = default
        )
        {
            var db = eventData.Context!;
            if (
                CancelAfterChildrenAdded is not null
                && db.ChangeTracker.Entries<ForecastPoint>().Any(x => x.State == EntityState.Added)
            )
            {
                CancelAfterChildrenAdded.Cancel();
                token.ThrowIfCancellationRequested();
            }

            if (StaleRowVersion)
                foreach (
                    var entry in db
                        .ChangeTracker.Entries<ForecastSnapshot>()
                        .Where(x => x.State == EntityState.Modified)
                )
                    entry.Property(x => x.RowVersion).OriginalValue = new byte[8];
            if (
                FailAfterChildrenAdded
                && db.ChangeTracker.Entries<ForecastPoint>().Any(x => x.State == EntityState.Added)
            )
                throw new InvalidOperationException("fixture-write-failure");
            return base.SavingChangesAsync(eventData, result, token);
        }
    }

    [SqlServerFact]
    public async Task RealRowVersionConflictAndMidWriteRollbackPreserveOldCompletePackage()
    {
        await Reset();
        var faults = new Faults();
        await using var app = App(configure: s => s.AddDbContext<MeteoDbContext>(o => o.AddInterceptors(faults)));
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet();
        var key = Key(app, p);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        faults.StaleRowVersion = true;
        Assert.Equal(ForecastSaveResult.Conflict, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        faults.StaleRowVersion = false;
        faults.FailAfterChildrenAdded = true;
        Assert.Equal(ForecastSaveResult.Unavailable, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        faults.FailAfterChildrenAdded = false;
        var row = await store.ReadAsync(key, default);
        Assert.NotNull(row);
        Assert.Equal(p.Points.Count, row.Packet.Points.Count);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
    }

    [SqlServerFact]
    public async Task SqlWriteFailureReturnsOnlyNewUnpersistedForecastWithSafeWarning()
    {
        await Reset();
        var faults = new Faults { FailAfterChildrenAdded = true };
        var counter = new Counter();
        using var logs = new LogCapture();
        await using var app = App(counter, configure: s =>
        {
            s.AddDbContext<MeteoDbContext>(o => o.AddInterceptors(faults));
            s.AddLogging(logging => logging.AddProvider(logs));
        });
        var result = await Get(app);
        Assert.False(result.CacheHit);
        Assert.False(result.CachePersisted);
        Assert.Null(result.ExpiresAtUtc);
        Assert.Contains("forecast_cache_unavailable", result.Warnings);
        var diagnostic = Assert.Single(logs.Lines, x =>
            x.StartsWith("Forecast cache write unavailable", StringComparison.Ordinal)
        );
        Assert.Contains("Stage Save", diagnostic);
        Assert.Contains("SqlError", diagnostic);
        Assert.Contains("ElapsedMs", diagnostic);
        Assert.DoesNotContain("fixture-write-failure", diagnostic);
        await using var db = sql.CreateContext();
        Assert.Equal(0, await db.ForecastSnapshots.CountAsync());
        Assert.Equal(0, await db.ForecastPoints.CountAsync());
    }

    [SqlServerFact]
    public async Task ActualSqlReadWriteOutageIsTypedAndCannotExposeExceptionText()
    {
        await using var app = App(
            connection: "Server=127.0.0.1,1;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=1"
        );
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet();
        var key = Key(app, p);
        await Assert.ThrowsAsync<ForecastStoreException>(() => store.ReadAsync(key, default));
        Assert.Equal(ForecastSaveResult.Unavailable, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        var result = await Get(app);
        Assert.False(result.CachePersisted);
        Assert.Contains("forecast_cache_unavailable", result.Warnings);
        Assert.DoesNotContain("SqlException", JsonSerializer.Serialize(result));
        Assert.DoesNotContain("127.0.0.1", JsonSerializer.Serialize(result));
    }

    [SqlServerFact]
    public async Task CorruptJsonAlgorithmAndTimezoneNeverReturnHit()
    {
        await Reset();
        await using var app = App();
        var first = await Get(app);
        var store = app.Services.GetRequiredService<IForecastStore>();
        var key = Key(app, first);
        await using var db = sql.CreateContext();
        await db.ForecastSnapshots.ExecuteUpdateAsync(s => s.SetProperty(x => x.ProvenanceJson, "{}"));
        Assert.Null(await store.ReadAsync(key, default));
        await db.ForecastSnapshots.ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.TimeZoneId, "Europe/Kyiv").SetProperty(x => x.ProviderConfigVersion, "old-providers")
        );
        Assert.Null(await store.ReadAsync(key, default));
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(Packet(), Now.AddHours(1)), default));
        await db.ForecastSnapshots.ExecuteUpdateAsync(s => s.SetProperty(x => x.AlgorithmVersion, "old-algorithm"));
        Assert.Null(await store.ReadAsync(key, default));
        await db.ForecastSnapshots.ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.AlgorithmVersion, ForecastPacket.AlgorithmVersion)
                .SetProperty(x => x.TimeZoneId, "Etc/UTC")
        );
        Assert.Null(await store.ReadAsync(key, default));
    }

    [SqlServerFact]
    public async Task CleanupBatchesDeleteOnlyExpiredAggregatesAndKeepMetPendingBodyAndValidators()
    {
        await Reset();
        var clock = new FakeTimeProvider(Now);
        await using var app = App(clock: clock, configure: s =>
            s.Configure<ForecastCacheOptions>(o => o.CleanupBatchSize = 1)
        );
        var store = app.Services.GetRequiredService<IForecastStore>();
        var keys = app.Services.GetRequiredService<ForecastCacheKeyFactory>();
        var old = Packet(Now.AddMinutes(-59));
        var fresh = Packet();
        Assert.Equal(
            ForecastSaveResult.Saved,
            await store.SaveAsync(Key(app, old), new(old, Now.AddMinutes(1)), default)
        );
        await using (var db = sql.CreateContext())
        {
            db.ProviderResponses.Add(
                new()
                {
                    ProviderId = "MetNorway",
                    EndpointVersion = "compact-v2",
                    CoordinateKey = "50.4546,30.5238",
                    BodySchemaVersion = "met-v1",
                    BodyJson = "{}",
                    RequestPending = true,
                    NextAllowedRequestAtUtc = DateTimeOffset.MaxValue,
                    LastModifiedHeader = "Mon, 09 Nov 2026 11:00:00 GMT",
                }
            );
            await db.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromMinutes(2));

        var updated = Packet(Now.AddMinutes(2));
        var cleanup = store.CleanupAsync(default);
        var save = store.SaveAsync(
            keys.Create(Location.Location.Coordinates, "Europe/Kyiv", Now.AddMinutes(2)),
            new(updated, Now.AddHours(1)),
            default
        );
        await cleanup;
        Assert.Equal(ForecastSaveResult.Saved, await save);
        Assert.NotNull(await store.ReadAsync(Key(app, updated), default));
        await using var verify = sql.CreateContext();
        var met = await verify.ProviderResponses.SingleAsync();
        Assert.True(met.RequestPending);
        Assert.Equal("{}", met.BodyJson);
        Assert.NotNull(met.LastModifiedHeader);
    }

    [SqlServerFact]
    public async Task CapacityAndCancellationCannotCreateDuplicatesOrHalfPackages()
    {
        await Reset();
        await using var app = App(configure: s => s.Configure<ForecastCacheOptions>(o => o.MaxSnapshots = 1));
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet();
        var key = Key(app, p);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        var other = p with
        {
            Location = p.Location with
            {
                Location = p.Location.Location with
                {
                    Coordinates = new(51, 31)
                }
            },
        };
        var otherKey = app
            .Services.GetRequiredService<ForecastCacheKeyFactory>()
            .Create(other.Location.Location.Coordinates, "Europe/Kyiv", Now);
        Assert.Equal(
            ForecastSaveResult.Capacity,
            await store.SaveAsync(otherKey, new(other, Now.AddHours(1)), default)
        );
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync(key, new(p, Now.AddHours(1)), cancelled.Token)
        );
        await using var db = sql.CreateContext();
        Assert.Equal(1, await db.ForecastSnapshots.CountAsync());
        Assert.Equal(p.Points.Count, await db.ForecastPoints.CountAsync());
    }

    [SqlServerFact]
    public async Task UnknownLocationZoneUsesProvisionalFlightThenFinalSqlIdentity()
    {
        await Reset();
        var counter = new Counter();
        await using var app = App(counter, configure: s => s.AddSingleton<IConfirmedLocationReader>(new Reader(null)));
        var first = await Get(app);
        Assert.True(first.CachePersisted);
        Assert.Equal("Europe/Kyiv", first.Range.Zone.Id);
        Assert.Equal("OpenMeteo", first.Range.Zone.Source);
        Assert.True((await Get(app)).CacheHit);
        Assert.Equal(4, counter.Calls);
        await using var db = sql.CreateContext();
        var row = await db.ForecastSnapshots.SingleAsync();
        Assert.DoesNotContain("provisional", row.CacheKey);
        Assert.Equal("Europe/Kyiv", row.TimeZoneId);
    }

    [SqlServerFact]
    public async Task WarmSqlHitAdaptsThreeHourBoundaryWithoutCallingProviders()
    {
        await Reset();
        var at = Now.AddMinutes(-2);
        var clock = new FakeTimeProvider(at);
        var counter = new Counter();
        await using var app = App(counter, clock);
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet(at);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(Key(app, p), new(p, at.AddHours(1)), default));
        clock.Advance(TimeSpan.FromMinutes(4));
        var hit = await Get(app);
        Assert.True(hit.CacheHit);
        Assert.Equal(0, counter.Calls);
        Assert.Equal(Now.AddHours(3), hit.Range.Slots[0]);
        Assert.Equal(p.Points.Count - 1, hit.Points.Count);
        Assert.Equal(at.AddHours(1), hit.ExpiresAtUtc);
        await using var db = sql.CreateContext();
        Assert.Equal(p.Points.Count, await db.ForecastPoints.CountAsync());
    }

    [SqlServerFact]
    public async Task LocalMidnightCreatesSeparateKeyAndCannotReuseYesterday()
    {
        await Reset();
        var at = Now.Date.AddHours(21).AddMinutes(50);
        var before = new DateTimeOffset(at, TimeSpan.Zero);
        var clock = new FakeTimeProvider(before);
        await using var app = App(clock: clock);
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet(before);
        var oldKey = Key(app, p);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(oldKey, new(p, before.AddHours(1)), default));
        clock.Advance(TimeSpan.FromMinutes(20));
        var keys = app.Services.GetRequiredService<ForecastCacheKeyFactory>();
        var key = keys.Create(Location.Location.Coordinates, "Europe/Kyiv", clock.GetUtcNow());
        Assert.NotEqual(oldKey.Value, key.Value);
        Assert.Null(await store.ReadAsync(key, default));
        var next = Packet(clock.GetUtcNow());
        Assert.Equal(
            ForecastSaveResult.Saved,
            await store.SaveAsync(key, new(next, clock.GetUtcNow().AddHours(1)), default)
        );
        await using var db = sql.CreateContext();
        Assert.Equal(2, await db.ForecastSnapshots.CountAsync());
    }

    [SqlServerFact]
    public async Task MidWriteCancellationRollsBackAndUniqueKeyIsEnforcedBySql()
    {
        await Reset();
        var faults = new Faults();
        await using var app = App(configure: s => s.AddDbContext<MeteoDbContext>(o => o.AddInterceptors(faults)));
        var store = app.Services.GetRequiredService<IForecastStore>();
        var p = Packet();
        var key = Key(app, p);
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(p, Now.AddHours(1)), default));
        using var cancel = new CancellationTokenSource();
        faults.CancelAfterChildrenAdded = cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync(key, new(p, Now.AddHours(1)), cancel.Token)
        );
        faults.CancelAfterChildrenAdded = null;
        Assert.NotNull(await store.ReadAsync(key, default));
        await using var db = sql.CreateContext();
        var duplicate = new ForecastSnapshot();
        ForecastSqlCodec.Write(duplicate, key, new(p, Now.AddHours(1)));
        db.ForecastSnapshots.Add(duplicate);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 });
    }

    [SqlServerFact]
    public async Task CleanupHonorsBatchLimitAndLeavesFreshSnapshot()
    {
        await Reset();
        await using var app = App(configure: s => s.Configure<ForecastCacheOptions>(o => o.CleanupBatchSize = 1));
        var store = app.Services.GetRequiredService<IForecastStore>();
        await using (var db = sql.CreateContext())
        {
            foreach (var days in new[] { -1, -2 })
            {
                var old = Packet(Now.AddDays(days));
                var row = new ForecastSnapshot();
                ForecastSqlCodec.Write(row, Key(app, old), new(old, old.CollectionStartedAtUtc.AddHours(1)));
                db.ForecastSnapshots.Add(row);
            }

            await db.SaveChangesAsync();
        }

        var fresh = Packet();
        Assert.Equal(
            ForecastSaveResult.Saved,
            await store.SaveAsync(Key(app, fresh), new(fresh, Now.AddHours(1)), default)
        );
        Assert.Equal(1, await store.CleanupAsync(default));
        await using var verify = sql.CreateContext();
        Assert.Equal(2, await verify.ForecastSnapshots.CountAsync());
        Assert.NotNull(await store.ReadAsync(Key(app, fresh), default));
        Assert.Equal(1, await store.CleanupAsync(default));
        Assert.Equal(0, await store.CleanupAsync(default));
    }

    [SqlServerFact]
    public async Task CancellingFirstHttpScopeDoesNotCancelOtherWaiterOrSqlSave()
    {
        await Reset();
        var counter = new Counter { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var app = App(counter);
        using var cancelled = new CancellationTokenSource();
        var first = Get(app, token: cancelled.Token);
        await counter.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = Get(app);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        counter.Hold.SetResult();
        var result = await second;
        Assert.True(result.CachePersisted);
        Assert.Equal(4, counter.Calls);
        Assert.True((await Get(app)).CacheHit);
    }

    [SqlServerFact]
    public async Task ValidateOnStartRejectsTtlAboveSixty()
    {
        await using var app = App(configure: s => s.Configure<ForecastCacheOptions>(o => o.TtlMinutes = 61));
        var error = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(async () =>
        {
            await Task.Yield();
            using var client = app.CreateHttpsClient();
        });
        Assert.Contains("ForecastCache", error.Message);
    }
}
