using System.Data;
using System.Text.Json;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Persistence.Stores;

// SQL-сховище видає цілісний пакет і транзакційно замінює його разом із точками.
public sealed class ForecastStore(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ForecastCachePolicy policy,
    ForecastCacheKeyFactory keys,
    IOptions<ForecastCacheOptions> options,
    ILogger<ForecastStore> logger
) : IForecastStore
{
    // Читання поєднує перевірку строку, декодування та валідацію збереженого прогнозу.
    public async Task<StoredForecast?> ReadAsync(ForecastCacheKey key, CancellationToken cancellationToken)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();

            await using var tx = await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken
            );
            // Пакет і його точки читаються в одній транзакції без частково заміненого вмісту.
            var query = db.ForecastSnapshots.AsNoTracking().Where(x => x.ExpiresAtUtc > clock.GetUtcNow());
            if (key.TimeZoneId is not null)
                query = query.Where(x => x.CacheKey == key.Value);
            else
                query = query.Where(x =>
                    x.Latitude == key.Coordinates.Latitude
                    && x.Longitude == key.Coordinates.Longitude
                    && x.AlgorithmVersion == key.AlgorithmVersion
                    && x.ProviderConfigVersion == key.ProviderConfigVersion
                );
            var rows = await query
                .OrderByDescending(x => x.AggregatedAtUtc)
                .Take(8)
                .Include(x => x.Points)
                .AsSingleQuery()
                .ToArrayAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            if (key.TimeZoneId is null && rows.Length == 8)
                return null;
            var valid = new List<StoredForecast>();
            foreach (var row in rows)
            {
                var now = clock.GetUtcNow();
                var finalKey = keys.Create(key.Coordinates, row.TimeZoneId, now, key.AlgorithmVersion);
                if (
                    row.CacheKey != finalKey.Value
                    || row.ProviderConfigVersion != key.ProviderConfigVersion
                    || row.AlgorithmVersion != key.AlgorithmVersion
                )
                    continue;
                var stored = ForecastSqlCodec.Read(row);
                if (stored is not null && policy.IsValid(stored, finalKey, now))
                    valid.Add(stored);
                else
                    logger.LogWarning("Forecast cache record rejected: invalid metadata or coverage.");
            }

            return valid.Select(x => x.Packet.Range.Zone.Id).Distinct().Count() == 1 ? valid.FirstOrDefault() : null;
        }
        catch (Exception e) when (e is SqlException or InvalidOperationException)
        {
            logger.LogWarning(
                "Forecast cache read unavailable. Stage {Stage}, SqlError {SqlError}, ElapsedMs {ElapsedMs}",
                "Read",
                (e as SqlException)?.Number,
                elapsed.ElapsedMilliseconds
            );
            throw new ForecastStoreException();
        }
    }

    // Збереження враховує версію рядка, місткість кешу та результат конкурентної заміни.
    public async Task<ForecastSaveResult> SaveAsync(
        ForecastCacheKey key,
        StoredForecast forecast,
        CancellationToken cancellationToken
    )
    {
        if (key.TimeZoneId is null || !policy.IsValid(forecast, key, clock.GetUtcNow()))
            return ForecastSaveResult.Invalid;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var replacement = new ForecastSnapshot();
            ForecastSqlCodec.Write(replacement, key, forecast);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken
            );
            var row = await db.ForecastSnapshots.SingleOrDefaultAsync(x => x.CacheKey == key.Value, cancellationToken);
            if (row is null)
            {
                if (await db.ForecastSnapshots.CountAsync(cancellationToken) >= options.Value.MaxSnapshots)
                    return ForecastSaveResult.Capacity;
                db.ForecastSnapshots.Add(replacement);
            }
            else
            {
                replacement.Id = row.Id;
                replacement.RowVersion = row.RowVersion;
                // Метадані та всі точки пакета замінюються атомарно в межах спільної транзакції.
                db.Entry(row).CurrentValues.SetValues(replacement);
                db.Entry(row).Property(x => x.CoverageJson).IsModified = true;
                await db.SaveChangesAsync(cancellationToken);
                await db.ForecastPoints.Where(x => x.SnapshotId == row.Id).ExecuteDeleteAsync(cancellationToken);
                foreach (var point in replacement.Points)
                {
                    point.SnapshotId = row.Id;
                    db.ForecastPoints.Add(point);
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            if (forecast.ExpiresAtUtc <= clock.GetUtcNow())
                return ForecastSaveResult.Invalid;
            await tx.CommitAsync(cancellationToken);
            return ForecastSaveResult.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ForecastSaveResult.Conflict;
        }
        catch (Exception e)
            when (e is SqlException { Number: 2601 or 2627 or 1205 }
                || e is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 1205 } }
            )
        {
            return ForecastSaveResult.Conflict;
        }
        catch (Exception e) when (e is SqlException or DbUpdateException or InvalidOperationException)
        {
            logger.LogWarning(
                "Forecast cache write unavailable; transaction rolled back. Stage {Stage}, SqlError {SqlError}, ElapsedMs {ElapsedMs}",
                "Save",
                (e as SqlException ?? e.InnerException as SqlException)?.Number,
                elapsed.ElapsedMilliseconds
            );
            return ForecastSaveResult.Unavailable;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            return ForecastSaveResult.Invalid;
        }
    }

    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            // Фонове очищення обмежується пакетом прострочених записів.
            var ids = await db
                .ForecastSnapshots.Where(x => x.ExpiresAtUtc <= now)
                .OrderBy(x => x.ExpiresAtUtc)
                .Select(x => x.Id)
                .Take(options.Value.CleanupBatchSize)
                .ToArrayAsync(cancellationToken);

            var count = await db
                .ForecastSnapshots.Where(x => ids.Contains(x.Id) && x.ExpiresAtUtc <= now)
                .ExecuteDeleteAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return count;
        }
        catch (Exception e) when (e is SqlException or InvalidOperationException)
        {
            throw new ForecastStoreException();
        }
    }
}
