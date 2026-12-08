using System.Diagnostics;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Сервіс прогнозу поєднує читання кешу зі спільним оновленням для відсутнього пакета.
public sealed class ForecastService(
    IConfirmedLocationReader locations,
    IForecastStore store,
    ForecastCacheKeyFactory keys,
    ForecastCachePolicy policy,
    ForecastRefreshCoordinator coordinator,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<ForecastOptions> budgets,
    IOptions<ForecastCacheOptions> cache,
    ILogger<ForecastService> logger
) : IForecastService
{
    public async Task<ForecastPacket> GetAsync(Guid locationId, CancellationToken cancellationToken)
    {
        if (locationId == Guid.Empty)
            throw new ForecastException(ForecastError.InvalidLocation);
        var started = clock.GetTimestamp();
        var total = TimeSpan.FromSeconds(budgets.Value.TotalTimeoutSeconds);
        using var deadline = new CancellationTokenSource(total, clock);
        using var pipeline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            LocationRef? location;
            try
            {
                location = await ObserveWait(locations.GetByIdAsync(locationId, pipeline.Token), pipeline.Token);
            }
            catch (LocationException e) when (e.Error == LocationError.StorageUnavailable)
            {
                throw new ForecastException(ForecastError.StorageUnavailable);
            }

            if (location is null)
                throw new ForecastException(ForecastError.NotFound);
            // Збережений пакет перевіряється та проєктується на поточний час перед видачею.
            var key = keys.Create(location.Location.Coordinates, location.Location.TimeZoneId, clock.GetUtcNow());
            if (
                cache.Value.Enabled
                && await ReadAsync(key, pipeline.Token) is { } hit
                && ForecastCachePolicy.Project(hit, location, clock.GetUtcNow()) is { } projection
            )
            {
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Forecast SQL cache hit; TraceId {TraceId}", Activity.Current?.Id);
                return projection with
                {
                    CacheHit = true,
                    CachePersisted = true,
                    ExpiresAtUtc = hit.ExpiresAtUtc
                };
            }

            var remaining = total - clock.GetElapsedTime(started);

            var scopeFactory = scopes;
            // Одночасні запити одного ключа очікують спільне оновлення прогнозу.
            var packet = await coordinator.RunAsync(
                key.Value,
                ct => RefreshAsync(scopeFactory, locationId, key, remaining, ct),
                remaining,
                pipeline.Token
            );
            var now = clock.GetUtcNow();
            if (packet.ExpiresAtUtc is { } expiry)
            {
                var adapted = ForecastCachePolicy.Project(new(packet, expiry), location, now);
                if (adapted is null)
                    throw new ForecastException(ForecastError.Unavailable);
                return adapted;
            }

            if (policy.Expiry(packet) is { } candidate)
                return ForecastCachePolicy.Project(new(packet, candidate), location, now)
                    ?? throw new ForecastException(ForecastError.Unavailable);
            return packet with
            {
                Location = location
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ForecastException(ForecastError.Unavailable);
        }
    }

    private static async Task<ForecastPacket> RefreshAsync(
        IServiceScopeFactory scopes,
        Guid locationId,
        ForecastCacheKey key,
        TimeSpan budget,
        CancellationToken token
    )
    {
        // Оновлення має власну область залежностей, незалежну від першого HTTP-запиту.
        await using var scope = scopes.CreateAsyncScope();
        var fresh = scope.ServiceProvider.GetRequiredService<RefreshOperation>();
        return await fresh.ExecuteAsync(locationId, key, budget, token);
    }

    private async Task<StoredForecast?> ReadAsync(ForecastCacheKey key, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromMilliseconds(cache.Value.StoreTimeoutMilliseconds),
            clock
        );
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            return await ObserveWait(store.ReadAsync(key, linked.Token), linked.Token);
        }
        catch (ForecastStoreException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    // Після скасування очікування помилка незавершеної задачі залишається спостережуваною.
    internal static async Task<T> ObserveWait<T>(Task<T> task, CancellationToken token)
    {
        try
        {
            return await task.WaitAsync(token);
        }
        catch
        {
            _ = task.ContinueWith(
                t =>
                {
                    _ = t.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
            throw;
        }
    }
}

// Окрема операція оновлення виконує повторне читання, збір і збереження в межах бюджету.
public sealed class RefreshOperation(
    ForecastCollector collector,
    IForecastStore store,
    ForecastCacheKeyFactory keys,
    ForecastCachePolicy policy,
    TimeProvider clock,
    IOptions<ForecastCacheOptions> cache
)
{
    public async Task<ForecastPacket> ExecuteAsync(
        Guid locationId,
        ForecastCacheKey key,
        TimeSpan budget,
        CancellationToken token
    )
    {
        var started = clock.GetTimestamp();
        if (cache.Value.Enabled)
        {
            using var read = new CancellationTokenSource(
                TimeSpan.FromMilliseconds(cache.Value.StoreTimeoutMilliseconds),
                clock
            );
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, read.Token);
            try
            {
                // Повторне читання враховує пакет, збережений перед початком спільного оновлення.
                if (await ForecastService.ObserveWait(store.ReadAsync(key, linked.Token), linked.Token) is { } hit)
                    return hit.Packet with
                    {
                        CacheHit = true,
                        CachePersisted = true,
                        ExpiresAtUtc = hit.ExpiresAtUtc
                    };
            }
            catch (ForecastStoreException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }

        var remaining = budget - clock.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
            throw new ForecastException(ForecastError.Unavailable);
        var packet = await collector.GetAsync(locationId, token, remaining);
        if (!cache.Value.Enabled)
            return packet;
        token.ThrowIfCancellationRequested();
        var expiry = policy.Expiry(packet);
        if (expiry is null || expiry <= clock.GetUtcNow())
            throw new ForecastException(ForecastError.Unavailable);
        var finalKey = keys.Create(packet.Location.Location.Coordinates, packet.Range.Zone.Id, packet.AggregatedAtUtc);
        ForecastSaveResult saved;
        using var write = new CancellationTokenSource(
            TimeSpan.FromMilliseconds(cache.Value.StoreTimeoutMilliseconds),
            clock
        );
        using var saveToken = CancellationTokenSource.CreateLinkedTokenSource(token, write.Token);
        try
        {
            saved = await ForecastService.ObserveWait(
                store.SaveAsync(finalKey, new(packet, expiry.Value), saveToken.Token),
                saveToken.Token
            );
        }
        catch (ForecastStoreException)
        {
            saved = ForecastSaveResult.Unavailable;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            saved = ForecastSaveResult.Unavailable;
        }

        token.ThrowIfCancellationRequested();
        if (saved == ForecastSaveResult.Saved)
            return packet with
            {
                CachePersisted = true,
                ExpiresAtUtc = expiry
            };
        return packet with
        {
            // Невдале збереження не підміняє новий прогноз застарілим пакетом.
            Warnings = packet.Warnings.Append("forecast_cache_unavailable").Distinct().ToArray()
        };
    }
}
