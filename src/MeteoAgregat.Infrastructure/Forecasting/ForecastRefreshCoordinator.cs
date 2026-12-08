using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Координатор об’єднує оновлення одного ключа та обмежує кількість активних ключів.
public sealed class ForecastRefreshCoordinator(
    TimeProvider clock,
    IOptions<ForecastCacheOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<ForecastRefreshCoordinator> logger
) : IHostedService, IDisposable
{
    private readonly CancellationTokenSource shutdown = new();
    private readonly object sync = new();
    private readonly Dictionary<string, Task<ForecastPacket>> active = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> failures = new(StringComparer.Ordinal);
    private bool stopping;
    private int disposed;

    public int ActiveCount
    {
        get
        {
            lock (sync)
                return active.Count;
        }
    }

    public int FailureCount
    {
        get
        {
            lock (sync)
                return failures.Count;
        }
    }

    public Task<ForecastPacket> RunAsync(
        string key,
        Func<CancellationToken, Task<ForecastPacket>> refresh,
        TimeSpan budget,
        CancellationToken waiter
    )
    {
        waiter.ThrowIfCancellationRequested();
        Task<ForecastPacket> shared;
        lock (sync)
        {
            if (stopping || lifetime.ApplicationStopping.IsCancellationRequested || budget <= TimeSpan.Zero)
                throw new ForecastException(ForecastError.Unavailable);
            // Для одного ключа створюється лише одна активна задача оновлення в цьому процесі.
            if (!active.TryGetValue(key, out shared!))
            {
                var now = clock.GetUtcNow();
                foreach (var old in failures.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
                    failures.Remove(old);
                if (failures.ContainsKey(key) || active.Count >= options.Value.MaxConcurrentRefreshKeys)
                    throw new ForecastException(ForecastError.Unavailable);
                var completion = new TaskCompletionSource<ForecastPacket>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                shared = completion.Task;
                active.Add(key, shared);

                _ = shared.ContinueWith(
                    t =>
                    {
                        _ = t.Exception;
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
                _ = ExecuteAsync(key, completion, refresh, budget);
            }
        }

        // Скасування окремого очікування не скасовує спільне оновлення.
        return shared.WaitAsync(waiter);
    }

    private async Task ExecuteAsync(
        string key,
        TaskCompletionSource<ForecastPacket> completion,
        Func<CancellationToken, Task<ForecastPacket>> refresh,
        TimeSpan budget
    )
    {
        using var deadline = new CancellationTokenSource(budget, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            deadline.Token,
            lifetime.ApplicationStopping,
            shutdown.Token
        );
        try
        {
            var work = refresh(linked.Token);
            ForecastPacket packet;
            try
            {
                packet = await work.WaitAsync(linked.Token);
            }
            catch
            {
                _ = work.ContinueWith(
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

            lock (sync)
            {
                active.Remove(key);
                if (
                    packet.Warnings.Contains("forecast_cache_unavailable")
                    || packet.Warnings.Contains("forecast_cache_unusable")
                )
                    RecordFailure(key);
                completion.TrySetResult(packet);
            }
        }
        catch (Exception e)
        {
            lock (sync)
            {
                active.Remove(key);
                RecordFailure(key);
                completion.TrySetException(
                    e is OperationCanceledException ? new ForecastException(ForecastError.Unavailable) : e
                );
            }

            logger.LogWarning("Forecast refresh ended unsuccessfully; shared state released.");
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // Коротка пауза після невдачі обмежує повторні оновлення того самого ключа.
    private void RecordFailure(string key)
    {
        if (failures.Count >= options.Value.MaxConcurrentRefreshKeys * 4)
            failures.Remove(failures.MinBy(x => x.Value).Key);
        failures[key] = clock.GetUtcNow().AddSeconds(options.Value.FailureBackoffSeconds);
    }

    // Зупинка застосунку скасовує спільні оновлення та очікує завершення їхньої роботи.
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task[] pending;
        Task cancel;
        lock (sync)
        {
            if (disposed != 0)
                return;
            stopping = true;
            pending = active.Values.ToArray();
            cancel = shutdown.CancelAsync();
        }

        await cancel;
        try
        {
            await Task.WhenAll(pending).WaitAsync(cancellationToken);
        }
        catch (Exception e) when (e is ForecastException or OperationCanceledException) { }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed != 0)
                return;
            disposed = 1;
            stopping = true;
            shutdown.Cancel();
            shutdown.Dispose();
        }
    }
}
