using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Обмежувач узгоджує чергу, інтервали й паузи повторних запитів для кожного джерела.
public sealed class WeatherRequestGate(TimeProvider clock, IOptions<WeatherHttpOptions> options) : IDisposable
{
    private sealed class State
    {
        public readonly SemaphoreSlim Semaphore = new(1, 1);
        public int Pending;
        public DateTimeOffset NextStart,
            RetryAt;
        public ProviderFailure Failure;
        public int? HttpStatus;
    }

    private readonly Dictionary<WeatherProviderId, State> states = Enum.GetValues<WeatherProviderId>()
        .ToDictionary(x => x, _ => new State());

    public async Task<IDisposable> EnterAsync(WeatherProviderId id, CancellationToken cancellationToken)
    {
        var state = states[id];
        if (Interlocked.Increment(ref state.Pending) > options.Value.MaxPendingRequests)
        {
            Interlocked.Decrement(ref state.Pending);
            throw new WeatherProviderException(ProviderFailure.Busy);
        }

        var entered = false;
        try
        {
            // Черга й мінімальний інтервал запитів обмежуються окремо для кожного джерела.
            await state.Semaphore.WaitAsync(cancellationToken);
            entered = true;
            if (clock.GetUtcNow() < state.RetryAt)
                throw new WeatherProviderException(state.Failure, state.HttpStatus, state.RetryAt);
            await PaceAsync(id, cancellationToken);
            return new Lease(() =>
            {
                state.Semaphore.Release();
                Interlocked.Decrement(ref state.Pending);
            });
        }
        catch
        {
            if (entered)
                state.Semaphore.Release();
            Interlocked.Decrement(ref state.Pending);
            throw;
        }
    }

    public async Task PaceAsync(WeatherProviderId id, CancellationToken cancellationToken)
    {
        var state = states[id];
        var wait = state.NextStart - clock.GetUtcNow();
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, clock, cancellationToken);
        var interval = id switch
        {
            WeatherProviderId.OpenMeteo => options.Value.OpenMeteoIntervalMs,
            WeatherProviderId.OpenWeather => options.Value.OpenWeatherIntervalMs,
            WeatherProviderId.MetNorway => options.Value.MetNorwayIntervalMs,
            WeatherProviderId.WeatherApi => options.Value.WeatherApiIntervalMs,
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
        state.NextStart = clock.GetUtcNow().AddMilliseconds(interval);
    }

    public DateTimeOffset Block(
        WeatherProviderId id,
        ProviderFailure failure,
        int? status,
        DateTimeOffset? retryAt = null
    )
    {
        var state = states[id];
        var fallback = clock
            .GetUtcNow()
            .AddSeconds(options.Value.BackoffSeconds)
            .AddMilliseconds(Random.Shared.Next(options.Value.BackoffJitterMs + 1));
        var until = retryAt > clock.GetUtcNow() ? retryAt.Value : fallback;
        // Нові обмеження повтору можуть подовжити чинну паузу, але не скоротити її.
        if (until > state.RetryAt)
        {
            state.RetryAt = until;
            state.Failure = failure;
            state.HttpStatus = status;
        }

        return state.RetryAt;
    }

    public void Dispose()
    {
        foreach (var state in states.Values)
            state.Semaphore.Dispose();
    }

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? action = release;

        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
}
