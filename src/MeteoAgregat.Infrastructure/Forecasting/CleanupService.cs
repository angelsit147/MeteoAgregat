using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Фонова служба періодично очищує прострочений кеш у межах окремого бюджету часу.
public sealed class CleanupService(
    IForecastStore store,
    TimeProvider clock,
    IOptions<ForecastCacheOptions> options,
    ILogger<CleanupService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(options.Value.CleanupIntervalMinutes), clock, stoppingToken);
                if (!options.Value.Enabled)
                    continue;
                using var timeout = new CancellationTokenSource(
                    TimeSpan.FromMilliseconds(options.Value.StoreTimeoutMilliseconds),
                    clock
                );
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
                var deleted = await store.CleanupAsync(linked.Token);
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Forecast cache cleanup removed {Count} expired snapshots.", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            // Недоступність сховища відкладає очищення до наступного циклу без зупинки служби.
            catch (Exception e) when (e is ForecastStoreException or OperationCanceledException)
            {
                logger.LogWarning("Forecast cache cleanup deferred; cache data retained.");
            }
        }
    }
}
