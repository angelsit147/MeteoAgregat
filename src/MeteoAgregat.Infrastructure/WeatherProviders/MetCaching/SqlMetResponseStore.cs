using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;

// SQL-сховище зберігає HTTP-стан MET між запусками та контролює місткість записів.
public sealed class SqlMetResponseStore(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<MetCacheOptions> options
) : IMetResponseStore
{
    public async Task<MetCacheEntry?> ReadAsync(MetCacheKey key, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var row = await Query(database, key).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            return row is null ? null : FromRow(row, key);
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            throw new MetCacheStoreException();
        }
    }

    public async Task SaveAsync(MetCacheEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var row = await Query(database, entry.Key).SingleOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                var now = clock.GetUtcNow();
                var owned = database.ProviderResponses.Where(x =>
                    x.ProviderId == MetCacheKey.Provider && x.EndpointVersion == MetCacheKey.Endpoint
                );
                var cutoff = now.AddDays(-options.Value.InactiveDays);
                var requestCutoff = now.AddMinutes(-options.Value.MinimumRequestIntervalMinutes);
                // Очищення не видаляє записи з незавершеним запитом або чинним обмеженням повтору.
                var unused = await owned
                    .Where(x =>
                        !x.RequestPending
                        && x.NextAllowedRequestAtUtc <= now
                        && x.LastRequestAtUtc != null
                        && x.LastRequestAtUtc <= requestCutoff
                        && (x.LastAccessedAtUtc ?? x.ValidatedAtUtc ?? x.DownloadedAtUtc) < cutoff
                    )
                    .OrderBy(x => x.LastAccessedAtUtc)
                    .Select(x => x.Id)
                    .Take(16)
                    .ToArrayAsync(cancellationToken);
                if (unused.Length != 0)
                    await owned.Where(x => unused.Contains(x.Id)).ExecuteDeleteAsync(cancellationToken);
                if (await owned.CountAsync(cancellationToken) >= options.Value.MaxEntries)
                {
                    // За заповненої місткості кандидат на витіснення має бути вже неактуальним.
                    var evict = await owned
                        .Where(x =>
                            !x.RequestPending
                            && x.NextAllowedRequestAtUtc <= now
                            && x.LastRequestAtUtc != null
                            && x.LastRequestAtUtc <= requestCutoff
                            && (x.HttpExpiresAtUtc == null || x.HttpExpiresAtUtc <= now)
                        )
                        .OrderBy(x => x.LastAccessedAtUtc)
                        .Select(x => (Guid?)x.Id)
                        .FirstOrDefaultAsync(cancellationToken);
                    if (evict is null)
                        throw new MetCacheStoreException(capacityExceeded: true);
                    await owned.Where(x => x.Id == evict).ExecuteDeleteAsync(cancellationToken);
                }

                row = new()
                {
                    ProviderId = MetCacheKey.Provider,
                    EndpointVersion = MetCacheKey.Endpoint,
                    CoordinateKey = entry.Key.CoordinateKey,
                    AltitudeKey = entry.Key.AltitudeKey,
                };
                database.ProviderResponses.Add(row);
            }

            row.BodyJson = entry.BodyJson;
            row.BodySchemaVersion = entry.SchemaVersion;
            row.LastModifiedHeader = entry.LastModified;
            row.HttpExpiresAtUtc = entry.HttpExpiresAtUtc;
            row.FreshUntilUtc = entry.FreshUntilUtc;
            row.PayloadUpdatedAtUtc = entry.IssuedAtUtc;
            row.DownloadedAtUtc = entry.DownloadedAtUtc;
            row.ValidatedAtUtc = entry.ValidatedAtUtc;
            row.ResponseDateAtUtc = entry.ResponseDateAtUtc;
            row.ResponseAgeSeconds = entry.ResponseAgeSeconds;
            row.NextAllowedRequestAtUtc = entry.NextAllowedAtUtc;
            row.LastAccessedAtUtc = entry.LastAccessedAtUtc;
            row.LastFailure = entry.LastFailure.ToString();
            row.LastHttpStatusCode = entry.LastHttpStatus;
            row.RequestPending = entry.RequestPending;
            row.LastRequestAtUtc = entry.LastRequestAtUtc;

            await database.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is SqlException or DbUpdateException or InvalidOperationException)
        {
            throw new MetCacheStoreException();
        }
    }

    private static IQueryable<ProviderResponseCache> Query(MeteoDbContext database, MetCacheKey key) =>
        database.ProviderResponses.Where(x =>
            x.ProviderId == MetCacheKey.Provider
            && x.EndpointVersion == MetCacheKey.Endpoint
            && x.CoordinateKey == key.CoordinateKey
            && x.AltitudeKey == key.AltitudeKey
        );

    private static MetCacheEntry FromRow(ProviderResponseCache row, MetCacheKey key) =>
        new(key)
        {
            BodyJson = row.BodyJson,
            SchemaVersion = row.BodySchemaVersion,
            LastModified = row.LastModifiedHeader,
            HttpExpiresAtUtc = row.HttpExpiresAtUtc,
            FreshUntilUtc = row.FreshUntilUtc,
            IssuedAtUtc = row.PayloadUpdatedAtUtc,
            DownloadedAtUtc = row.DownloadedAtUtc,
            ValidatedAtUtc = row.ValidatedAtUtc,
            ResponseDateAtUtc = row.ResponseDateAtUtc,
            ResponseAgeSeconds = row.ResponseAgeSeconds,
            LastAccessedAtUtc = row.LastAccessedAtUtc ?? row.ValidatedAtUtc ?? DateTimeOffset.MinValue,
            NextAllowedAtUtc = row.NextAllowedRequestAtUtc,
            LastHttpStatus = row.LastHttpStatusCode,
            RequestPending = row.RequestPending,
            LastRequestAtUtc = row.LastRequestAtUtc,
            LastFailure = Enum.TryParse<ProviderFailure>(row.LastFailure, out var failure)
                ? failure
                : ProviderFailure.CacheProtocolError,
        };
}
