using System.Net;
using System.Text;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "SqlServer")]
[Collection("SqlServer")]
public sealed class MetCacheSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private async Task ResetAsync()
    {
        await using var db = fixture.CreateContext();
        await db.ProviderResponses.ExecuteDeleteAsync();
    }

    [SqlServerFact]
    public async Task SqlBodyAndExactHeadersSurviveRestartAndReadsDoNotExtendExpiry()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        DateTimeOffset? downloaded;
        await using (var first = new WeatherHarness(clock: clock, connection: fixture.ConnectionString))
        {
            var provider = first.Provider(WeatherProviderId.MetNorway);
            var initial = await provider.GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(initial.IsSuccess);
            downloaded = initial.Forecast!.Source.DownloadedAtUtc;
            clock.Advance(TimeSpan.FromMinutes(20));
            var cached = await provider.GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(cached.IsSuccess);
            Assert.Equal(downloaded, cached.Forecast!.Source.DownloadedAtUtc);
            Assert.Equal(WeatherFixtures.Now, cached.Forecast.Source.ValidatedAtUtc);
            Assert.Equal(WeatherFixtures.Now.AddHours(1), cached.Forecast.Source.HttpExpiresAtUtc);
            Assert.Equal(1, first.Handler.Calls);
        }

        await using (var restarted = new WeatherHarness(clock: clock, connection: fixture.ConnectionString))
        {
            var result = await restarted
                .Provider(WeatherProviderId.MetNorway)
                .GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(result.IsSuccess);
            Assert.Equal(WeatherTransport.SqlCache, result.Forecast!.Source.Transport);
            Assert.Equal(downloaded, result.Forecast.Source.DownloadedAtUtc);
            Assert.Equal(0, restarted.Handler.Calls);
        }

        await using var db = fixture.CreateContext();
        var row = Assert.Single(await db.ProviderResponses.ToListAsync());
        Assert.Equal(Encoding.UTF8.GetString(WeatherFixtures.MetNorway()), row.BodyJson);
        Assert.Equal(WeatherFixtures.Now.AddHours(-1).ToString("r"), row.LastModifiedHeader);
        Assert.Equal(WeatherFixtures.Now.AddHours(1), row.HttpExpiresAtUtc);
        Assert.Equal(row.HttpExpiresAtUtc, row.FreshUntilUtc);
        Assert.False(row.RequestPending);
        Assert.Equal("50.4546,30.5238", row.CoordinateKey);
        Assert.Equal("none", row.AltitudeKey);
    }

    [SqlServerFact]
    public async Task ExactExpiryBoundaryMakesOneConditionalGetAnd304KeepsBodyDownloadAndModelTime()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        var count = 0;
        await using var host = new WeatherHarness(
            (request, _) =>
            {
                var current = Interlocked.Increment(ref count);
                if (current == 1)
                {
                    var initial = WeatherHarness.Response(WeatherFixtures.MetNorway(), clock.GetUtcNow());
                    initial.Content.Headers.Expires = clock.GetUtcNow().AddHours(3);
                    return Task.FromResult(initial);
                }

                Assert.Equal(
                    WeatherFixtures.Now.AddHours(-1).ToString("r"),
                    Assert.Single(request.Headers.GetValues("If-Modified-Since"))
                );
                var notModified = WeatherHarness.Response([], clock.GetUtcNow(), 304);
                notModified.Content.Headers.Remove("Last-Modified");
                return Task.FromResult(notModified);
            },
            clock,
            fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        var first = await provider.GetForecastAsync(WeatherHarness.Request, default);
        clock.Advance(TimeSpan.FromHours(3) - TimeSpan.FromTicks(1));
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.Equal(1, host.Handler.Calls);
        clock.Advance(TimeSpan.FromTicks(1));
        var result = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.True(result.IsSuccess);
        Assert.Equal(WeatherTransport.Revalidated, result.Forecast!.Source.Transport);
        Assert.Equal(first.Forecast!.Source.DownloadedAtUtc, result.Forecast.Source.DownloadedAtUtc);
        Assert.Equal(first.Forecast.Source.ProviderIssuedAtUtc, result.Forecast.Source.ProviderIssuedAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), result.Forecast.Source.ValidatedAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(4), result.Forecast.Source.HttpExpiresAtUtc);
        Assert.Equal(2, host.Handler.Calls);
        await using var db = fixture.CreateContext();
        var row = Assert.Single(await db.ProviderResponses.ToListAsync());
        Assert.Equal(Encoding.UTF8.GetString(WeatherFixtures.MetNorway()), row.BodyJson);
        Assert.Equal(WeatherFixtures.Now, row.DownloadedAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(3), row.ValidatedAtUtc);
    }

    [SqlServerFact]
    public async Task New200AtomicallyReplacesBodyAndMetadataAfterExpiry()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        var calls = 0;
        var replacement = WeatherFixtures.Edit(WeatherFixtures.MetNorway(), n =>
        {
            n["properties"]!["meta"]!["updated_at"] = WeatherFixtures.Now.AddMinutes(30).ToString("O");
            n["properties"]!["timeseries"]![0]!["data"]!["instant"]!["details"]!["air_temperature"] = 9.123456;
        });
        await using var host = new WeatherHarness(
            (_, _) =>
                Task.FromResult(
                    WeatherHarness.Response(++calls == 1 ? WeatherFixtures.MetNorway() : replacement, clock.GetUtcNow())
                ),
            clock,
            fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        clock.Advance(TimeSpan.FromHours(3));
        var updated = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(9.123456, updated.Forecast!.Points[0].TemperatureC);
        Assert.Equal(clock.GetUtcNow(), updated.Forecast.Source.DownloadedAtUtc);
        await using var db = fixture.CreateContext();
        var row = Assert.Single(await db.ProviderResponses.ToListAsync());
        Assert.Equal(Encoding.UTF8.GetString(replacement), row.BodyJson);
        Assert.Equal(WeatherFixtures.Now.AddMinutes(30), row.PayloadUpdatedAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(4), row.HttpExpiresAtUtc);
        Assert.False(row.RequestPending);
    }

    [SqlServerFact]
    public async Task ConcurrentRequestsCoalesceIntoOneGetAndOneSqlIdentity()
    {
        await ResetAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new WeatherHarness(
            async (_, ct) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(ct);
                return WeatherHarness.Response(WeatherFixtures.MetNorway(), WeatherFixtures.Now);
            },
            connection: fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        var pending = Enumerable
            .Range(0, 8)
            .Select(_ => provider.GetForecastAsync(WeatherHarness.Request, default))
            .ToArray();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();
        var results = await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Equal(1, host.Handler.Calls);
        await using var db = fixture.CreateContext();
        Assert.Single(await db.ProviderResponses.ToListAsync());
    }

    [SqlServerFact]
    public async Task MissingLastModifiedAllowsUnconditionalGetOnlyAfterExpiry()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using var host = new WeatherHarness(
            (request, _) =>
            {
                Assert.False(request.Headers.Contains("If-Modified-Since"));
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), clock.GetUtcNow());
                response.Content.Headers.Remove("Last-Modified");
                return Task.FromResult(response);
            },
            clock,
            fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.Equal(1, host.Handler.Calls);
        clock.Advance(TimeSpan.FromHours(3));
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.Equal(2, host.Handler.Calls);
    }

    [SqlServerFact]
    public async Task InvalidExpiresAnd304WithoutBodyNeverBecomeFreshAndAreBackedOff()
    {
        foreach (var scenario in new[] { "missing", "invalid", "past", "304", "age" })
        {
            await ResetAsync();
            await using var host = new WeatherHarness(
                (_, _) =>
                {
                    var response = WeatherHarness.Response(
                        WeatherFixtures.MetNorway(),
                        WeatherFixtures.Now,
                        scenario == "304" ? 304 : 200
                    );
                    if (scenario == "missing")
                        response.Content.Headers.Expires = null;
                    if (scenario == "invalid")
                    {
                        response.Content.Headers.Remove("Expires");
                        response.Content.Headers.TryAddWithoutValidation("Expires", "invalid-date");
                    }

                    if (scenario == "past")
                        response.Content.Headers.Expires = WeatherFixtures.Now.AddSeconds(-1);
                    if (scenario == "age")
                        response.Headers.Age = TimeSpan.MaxValue;
                    return Task.FromResult(response);
                },
                connection: fixture.ConnectionString
            );
            var provider = host.Provider(WeatherProviderId.MetNorway);
            Assert.Equal(
                ProviderFailure.CacheProtocolError,
                (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
            );
            Assert.Equal(
                ProviderFailure.CacheProtocolError,
                (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
            );
            Assert.Equal(1, host.Handler.Calls);
            await using var db = fixture.CreateContext();
            var row = Assert.Single(await db.ProviderResponses.ToListAsync());
            Assert.Null(row.BodyJson);
            Assert.Null(row.DownloadedAtUtc);
            Assert.Null(row.HttpExpiresAtUtc);
            Assert.True(row.NextAllowedRequestAtUtc > WeatherFixtures.Now);
            Assert.False(row.RequestPending);
        }
    }

    [SqlServerFact]
    public async Task Invalid304DoesNotExtendPreviousBodyFreshness()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        var calls = 0;
        await using var host = new WeatherHarness(
            (_, _) =>
                Task.FromResult(
                    ++calls == 1
                        ? WeatherHarness.Response(WeatherFixtures.MetNorway(), clock.GetUtcNow())
                        : WeatherHarness.Response([], clock.GetUtcNow(), 304, false)
                ),
            clock,
            fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(
            ProviderFailure.CacheProtocolError,
            (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        await using var db = fixture.CreateContext();
        var row = Assert.Single(await db.ProviderResponses.ToListAsync());
        Assert.Equal(WeatherFixtures.Now.AddHours(1), row.HttpExpiresAtUtc);
        Assert.Equal(WeatherFixtures.Now, row.ValidatedAtUtc);
        Assert.Equal(WeatherFixtures.Now, row.DownloadedAtUtc);
    }

    [SqlServerFact]
    public async Task RetryAfterSurvivesRestartAndUsesHttpDate()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using (
            var first = new WeatherHarness(
                (_, _) =>
                {
                    var response = WeatherHarness.Response([], clock.GetUtcNow(), 429, false);
                    response.Headers.RetryAfter = new(clock.GetUtcNow().AddHours(4));
                    return Task.FromResult(response);
                },
                clock,
                fixture.ConnectionString
            )
        )
            Assert.Equal(
                ProviderFailure.RateLimited,
                (
                    await first.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                ).Failure
            );
        clock.Advance(TimeSpan.FromHours(3));
        await using var restarted = new WeatherHarness(clock: clock, connection: fixture.ConnectionString);
        var provider = restarted.Provider(WeatherProviderId.MetNorway);
        var blocked = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.RateLimited, blocked.Failure);
        Assert.Equal(WeatherFixtures.Now.AddHours(4), blocked.RetryAtUtc);
        Assert.Equal(0, restarted.Handler.Calls);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.Equal(1, restarted.Handler.Calls);
    }

    [SqlServerFact]
    public async Task AltitudeIsInKeyAndCacheNeverEvictsUnexpiredMetadataToAdmitAnotherRequest()
    {
        await ResetAsync();
        await using var host = new WeatherHarness(connection: fixture.ConnectionString, configure: services =>
            services.AddSingleton<IOptions<MetCacheOptions>>(Options.Create(new MetCacheOptions { MaxEntries = 2 }))
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        Assert.True((await provider.GetForecastAsync(WeatherHarness.Request, default)).IsSuccess);
        Assert.True(
            (await provider.GetForecastAsync(WeatherHarness.Request with
            {
                AltitudeMeters = 10
            }, default)).IsSuccess
        );
        Assert.Equal(
            ProviderFailure.CacheCapacity,
            (await provider.GetForecastAsync(WeatherHarness.Request with
            {
                AltitudeMeters = 20
            }, default)).Failure
        );
        Assert.Equal(2, host.Handler.Calls);
        host.Clock.Advance(TimeSpan.FromHours(3));
        Assert.True(
            (await provider.GetForecastAsync(WeatherHarness.Request with
            {
                AltitudeMeters = 20
            }, default)).IsSuccess
        );
        Assert.Equal(3, host.Handler.Calls);
        Assert.Contains("altitude=20", host.Handler.Requests.Last().Uri.Query);
        await using var db = fixture.CreateContext();
        Assert.Equal(2, await db.ProviderResponses.CountAsync());
    }

    [SqlServerFact]
    public async Task SqlWriteFailureKeepsRealBodyInMemoryButRestartWithUnknownStateDoesNotGetAgain()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using (var host = FaultyHost(clock, out var controller))
        {
            var result = await host.Provider(WeatherProviderId.MetNorway)
                .GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(result.IsSuccess);
            Assert.False(result.Forecast!.Source.CachePersisted);
            controller.FailReads = true;
            var cached = await host.Provider(WeatherProviderId.MetNorway)
                .GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(cached.IsSuccess);
            Assert.Equal(WeatherTransport.MemoryCache, cached.Forecast!.Source.Transport);
            Assert.Equal(1, host.Handler.Calls);
        }

        await using var restarted = new WeatherHarness(clock: clock, connection: fixture.ConnectionString);
        Assert.Equal(
            ProviderFailure.CacheRecoveryRequired,
            (
                await restarted.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
            ).Failure
        );
        Assert.Equal(0, restarted.Handler.Calls);
    }

    [SqlServerFact]
    public async Task RecoveredSqlIsHealedFromMemoryWithoutRefetchThenSurvivesRestart()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using (var host = FaultyHost(clock, out var controller))
        {
            Assert.False(
                (await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default))
                    .Forecast!
                    .Source
                    .CachePersisted
            );
            controller.FailWrites = false;
            var recovered = await host.Provider(WeatherProviderId.MetNorway)
                .GetForecastAsync(WeatherHarness.Request, default);
            Assert.True(recovered.Forecast!.Source.CachePersisted);
            Assert.Equal(1, host.Handler.Calls);
        }

        await using var restarted = new WeatherHarness(clock: clock, connection: fixture.ConnectionString);
        Assert.True(
            (
                await restarted.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
            ).IsSuccess
        );
        Assert.Equal(0, restarted.Handler.Calls);
    }

    [SqlServerFact]
    public async Task UnknownSqlReadFailureCannotTriggerHttpAndSqlConstraintsRejectInvalidBody()
    {
        await ResetAsync();
        await using (var host = new WeatherHarness(connection: fixture.ConnectionString, configure: services =>
            {
                services.AddSingleton<SqlMetResponseStore>();
                services.AddSingleton<IMetResponseStore>(p => new SqlFaultStore(
                    p.GetRequiredService<SqlMetResponseStore>()
                )
                {
                    FailReads = true,
                });
            }))
        {
            Assert.Equal(
                ProviderFailure.CacheUnavailable,
                (
                    await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                ).Failure
            );
            Assert.Equal(0, host.Handler.Calls);
        }

        await using var healthy = new WeatherHarness(connection: fixture.ConnectionString);
        var store = healthy.Services.GetRequiredService<IMetResponseStore>();
        await Assert.ThrowsAsync<MetCacheStoreException>(() =>
            store.SaveAsync(
                new(MetCacheKey.From(WeatherHarness.Request))
                {
                    BodyJson = "not-json",
                    LastAccessedAtUtc = WeatherFixtures.Now,
                },
                default
            )
        );
        await Assert.ThrowsAsync<MetCacheStoreException>(() =>
            store.SaveAsync(
                new(MetCacheKey.From(WeatherHarness.Request))
                {
                    BodyJson = "{\"large\":\"" + new string('a', 2097153) + "\"}",
                    LastAccessedAtUtc = WeatherFixtures.Now,
                },
                default
            )
        );
    }

    [SqlServerFact]
    public async Task DowngradeRefusesToInventMissingBodyOrHttpTimes()
    {
        await ResetAsync();
        await using var host = new WeatherHarness(
            (_, _) => Task.FromResult(WeatherHarness.Response([], WeatherFixtures.Now, 403, false)),
            connection: fixture.ConnectionString
        );
        Assert.Equal(
            ProviderFailure.Forbidden,
            (await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        await using var database = fixture.CreateContext();
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            database.GetService<IMigrator>().MigrateAsync("20261108155427_LocationCountry")
        );
        Assert.Equal(51000, exception.Number);
        Assert.Equal(4, (await database.Database.GetAppliedMigrationsAsync()).Count());
        var entry = Assert.Single(await database.ProviderResponses.ToListAsync());
        Assert.Null(entry.BodyJson);
        Assert.Null(entry.DownloadedAtUtc);
        Assert.Null(entry.HttpExpiresAtUtc);
    }

    [SqlServerFact]
    public async Task DateAndAgeCanShortenFreshnessButNeverExtendRawExpires()
    {
        await ResetAsync();
        var clock = new FakeTimeProvider(WeatherFixtures.Now);
        await using var host = new WeatherHarness(
            (_, _) =>
            {
                var response = WeatherHarness.Response(WeatherFixtures.MetNorway(), clock.GetUtcNow());
                response.Headers.Age = TimeSpan.FromMinutes(20);
                return Task.FromResult(response);
            },
            clock,
            fixture.ConnectionString
        );
        var provider = host.Provider(WeatherProviderId.MetNorway);
        var first = await provider.GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(WeatherFixtures.Now.AddMinutes(40), first.Forecast!.Source.HttpExpiresAtUtc);
        clock.Advance(TimeSpan.FromMinutes(40));

        Assert.Equal(
            ProviderFailure.RefreshDeferred,
            (await provider.GetForecastAsync(WeatherHarness.Request, default)).Failure
        );
        Assert.Equal(1, host.Handler.Calls);
        await using var db = fixture.CreateContext();
        var row = Assert.Single(await db.ProviderResponses.ToListAsync());
        Assert.Equal(WeatherFixtures.Now.AddHours(3), row.NextAllowedRequestAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddHours(1), row.HttpExpiresAtUtc);
        Assert.Equal(WeatherFixtures.Now.AddMinutes(40), row.FreshUntilUtc);
        Assert.Equal(1200, row.ResponseAgeSeconds);
    }

    [SqlServerFact]
    public async Task LegacyMigrationBackfillsKnownCompletionWithoutExtendingFreshnessOrLosingBody()
    {
        await ResetAsync();
        await using var db = fixture.CreateContext();
        await db.GetService<IMigrator>().MigrateAsync("20261108180651_MetHttpCacheMetadata");
        var now = WeatherFixtures.Now;
        var expires = now.AddMinutes(20);
        var body = Encoding.UTF8.GetString(WeatherFixtures.MetNorway());
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO [ProviderResponses]
            ([Id],[ProviderId],[EndpointVersion],[CoordinateKey],[AltitudeKey],[BodyJson],[BodySchemaVersion],
             [DownloadedAtUtc],[ValidatedAtUtc],[HttpExpiresAtUtc],[FreshUntilUtc],[NextAllowedRequestAtUtc],
             [LastAccessedAtUtc],[LastFailure],[LastHttpStatusCode],[RequestPending])
            VALUES ({id},'met-norway','locationforecast-2.0/compact','50.4546,30.5238','none',
                {body},'met-lf2-json-v1',{now},{now},{expires},{expires},{expires},{now},'None',200,0)
            """
        );
        await db.GetService<IMigrator>().MigrateAsync();
        var row = Assert.Single(await db.ProviderResponses.AsNoTracking().ToListAsync());
        Assert.Equal(body, row.BodyJson);
        Assert.Equal(now, row.LastRequestAtUtc);
        Assert.Equal(now.AddHours(3), row.NextAllowedRequestAtUtc);
        Assert.Equal(expires, row.FreshUntilUtc);
        Assert.Equal(expires, row.HttpExpiresAtUtc);
        var clock = new FakeTimeProvider(now.AddHours(1));
        await using var host = new WeatherHarness(clock: clock, connection: fixture.ConnectionString);
        var result = await host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default);
        Assert.Equal(ProviderFailure.RefreshDeferred, result.Failure);
        Assert.Null(result.Forecast);
        Assert.Equal(0, host.Handler.Calls);
    }

    [SqlServerFact]
    public async Task PersistedUnknownRequestTimeCannotBeEvictedOrDownloadedAfterRestart()
    {
        await ResetAsync();
        await using var host = new WeatherHarness(connection: fixture.ConnectionString);
        var store = host.Services.GetRequiredService<IMetResponseStore>();
        await store.SaveAsync(
            new(MetCacheKey.From(WeatherHarness.Request))
            {
                LastFailure = ProviderFailure.NetworkError,
                NextAllowedAtUtc = WeatherFixtures.Now.AddDays(-10),
                LastAccessedAtUtc = WeatherFixtures.Now.AddDays(-40),
            },
            default
        );
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(_ =>
                    host.Provider(WeatherProviderId.MetNorway).GetForecastAsync(WeatherHarness.Request, default)
                )
        );
        Assert.All(results, r => Assert.Equal(ProviderFailure.CacheRecoveryRequired, r.Failure));
        Assert.Equal(0, host.Handler.Calls);
        await using var db = fixture.CreateContext();
        Assert.Single(await db.ProviderResponses.ToListAsync());
    }

    private WeatherHarness FaultyHost(FakeTimeProvider clock, out FaultController controller)
    {
        var state = new FaultController { FailWrites = true };
        controller = state;
        return new WeatherHarness(clock: clock, connection: fixture.ConnectionString, configure: services =>
        {
            services.AddSingleton<SqlMetResponseStore>();
            services.AddSingleton<IMetResponseStore>(p => new SqlFaultStore(
                p.GetRequiredService<SqlMetResponseStore>(),
                state
            ));
        });
    }

    private sealed class FaultController
    {
        public bool FailReads;
        public bool FailWrites;
    }

    private sealed class SqlFaultStore(IMetResponseStore inner, FaultController? controller = null) : IMetResponseStore
    {
        private int writes;

        public bool FailReads
        {
            get; init;
        }

        public Task<MetCacheEntry?> ReadAsync(MetCacheKey key, CancellationToken ct) =>
            FailReads || controller?.FailReads == true ? throw new MetCacheStoreException() : inner.ReadAsync(key, ct);

        public Task SaveAsync(MetCacheEntry entry, CancellationToken ct)
        {
            if (++writes > 1 && controller?.FailWrites == true)
                throw new MetCacheStoreException();
            return inner.SaveAsync(entry, ct);
        }
    }
}
