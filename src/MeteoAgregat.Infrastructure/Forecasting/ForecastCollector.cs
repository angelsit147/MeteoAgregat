using System.Diagnostics;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

public sealed class ForecastOptions
{
    public int CollectionTimeoutSeconds { get; set; } = 7;
    public int TotalTimeoutSeconds { get; set; } = 8;
    public int ProcessingReserveMilliseconds { get; set; } = 500;
}

// Збирач координує чотири адаптери та передає доступні результати алгоритму агрегації.
public sealed class ForecastCollector(
    IConfirmedLocationReader locations,
    IEnumerable<IWeatherProvider> providers,
    ConsensusCalculator calculator,
    TimeProvider clock,
    IOptions<ForecastOptions> options,
    ILogger<ForecastCollector> logger
)
{
    private readonly IWeatherProvider[] sources = Validate(providers);

    private static IWeatherProvider[] Validate(IEnumerable<IWeatherProvider> providers)
    {
        // Кожне метеорологічне джерело має бути зареєстроване рівно один раз.
        var list = providers.OrderBy(p => p.Id).ToArray();
        if (
            list.Select(p => p.Id).Distinct().Count() != list.Length
            || !list.Select(p => p.Id).ToHashSet().SetEquals(Enum.GetValues<WeatherProviderId>())
        )
            throw new InvalidOperationException("Register each weather provider exactly once.");
        return list;
    }

    // Підтверджена локація та часовий бюджет визначають збір і формування нового пакета.
    public async Task<ForecastPacket> GetAsync(
        Guid locationId,
        CancellationToken cancellationToken,
        TimeSpan? maximumDuration = null
    )
    {
        if (locationId == Guid.Empty)
            throw new ForecastException(ForecastError.InvalidLocation);
        var started = clock.GetUtcNow();
        var tick = clock.GetTimestamp();
        var total =
            maximumDuration is { } allowed && allowed < TimeSpan.FromSeconds(options.Value.TotalTimeoutSeconds)
                ? allowed
                : TimeSpan.FromSeconds(options.Value.TotalTimeoutSeconds);
        using var totalDeadline = new CancellationTokenSource(total, clock);
        using var pipeline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, totalDeadline.Token);
        try
        {
            LocationRef? location;
            try
            {
                var lookup = locations.GetByIdAsync(locationId, pipeline.Token);
                try
                {
                    location = await lookup.WaitAsync(pipeline.Token);
                }
                catch
                {
                    Observe(lookup);
                    throw;
                }
            }
            catch (LocationException e) when (e.Error == LocationError.StorageUnavailable)
            {
                throw new ForecastException(ForecastError.StorageUnavailable);
            }

            if (location is null)
                throw new ForecastException(ForecastError.NotFound);
            // Резерв часу на агрегацію вилучається зі спільного бюджету запиту.
            var remaining =
                total
                - clock.GetElapsedTime(tick)
                - TimeSpan.FromMilliseconds(options.Value.ProcessingReserveMilliseconds);
            var budget =
                remaining < TimeSpan.FromSeconds(options.Value.CollectionTimeoutSeconds)
                    ? remaining
                    : TimeSpan.FromSeconds(options.Value.CollectionTimeoutSeconds);
            if (budget <= TimeSpan.Zero)
                throw new ForecastException(ForecastError.Unavailable);
            using var collectionDeadline = new CancellationTokenSource(budget, clock);
            using var collection = CancellationTokenSource.CreateLinkedTokenSource(
                pipeline.Token,
                collectionDeadline.Token
            );
            var request = new WeatherRequest(location.Location.Coordinates);
            var collectionTick = clock.GetTimestamp();
            // Запити до всіх джерел запускаються паралельно зі спільним строком завершення.
            var tasks = sources
                .Select(p => FetchAsync(p, request, collectionTick, budget, collection.Token, cancellationToken))
                .ToArray();
            var all = Task.WhenAll(tasks);
            ProviderResult[] results;
            try
            {
                results = await all.WaitAsync(collection.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await collection.CancelAsync();

                Observe(all);
                // Після вичерпання часу зберігаються вже отримані результати джерел.
                results = new ProviderResult[sources.Length];
                for (var i = 0; i < tasks.Length; i++)
                {
                    if (tasks[i].IsFaulted)
                        await tasks[i];
                    results[i] = tasks[i].IsCompletedSuccessfully
                        ? await tasks[i]
                        : ProviderResult.Fail(sources[i].Id, ProviderFailure.Timeout);
                }
            }
            catch
            {
                await collection.CancelAsync();
                Observe(all);
                throw;
            }

            cancellationToken.ThrowIfCancellationRequested();
            pipeline.Token.ThrowIfCancellationRequested();
            var packet = calculator.Calculate(location, results, started, clock.GetUtcNow());
            if (!packet.Points.Any(p => p.Metrics[WeatherMetric.Temperature].Value.HasValue))
                throw new ForecastException(ForecastError.Unavailable);
            if (clock.GetElapsedTime(tick) >= total)
                throw new ForecastException(ForecastError.Unavailable);
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation(
                    "Forecast {Status}; {PointCount} slots; {DurationMs} ms; TraceId {TraceId}",
                    packet.Status,
                    packet.Points.Count,
                    clock.GetElapsedTime(tick).TotalMilliseconds,
                    Activity.Current?.Id
                );
            return packet;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ForecastException(ForecastError.Unavailable);
        }
    }

    // Відмова окремого адаптера повертається як результат без втрати відповідей інших джерел.
    private async Task<ProviderResult> FetchAsync(
        IWeatherProvider provider,
        WeatherRequest request,
        long started,
        TimeSpan budget,
        CancellationToken token,
        CancellationToken caller
    )
    {
        try
        {
            var result = await provider.GetForecastAsync(request, token);
            if (result.Provider != provider.Id)
                throw new InvalidOperationException("Provider identity mismatch.");
            if (token.IsCancellationRequested || clock.GetElapsedTime(started) >= budget)
                return ProviderResult.Fail(
                    provider.Id,
                    caller.IsCancellationRequested ? ProviderFailure.Cancelled : ProviderFailure.Timeout
                );
            return result;
        }
        catch (OperationCanceledException)
        {
            return ProviderResult.Fail(
                provider.Id,
                caller.IsCancellationRequested ? ProviderFailure.Cancelled : ProviderFailure.Timeout
            );
        }
    }

    // Помилки задач, що завершилися після припинення очікування, також спостерігаються.
    private void Observe(Task task) =>
        _ = task.ContinueWith(
            t =>
            {
                _ = t.Exception;
                logger.LogError("Late forecast task fault observed; TraceId {TraceId}", Activity.Current?.Id);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
}
