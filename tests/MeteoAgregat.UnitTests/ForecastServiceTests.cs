using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.UnitTests;

public sealed class ForecastServiceTests
{
    private static readonly WeatherNormalizer Normalizer = new(new());

    private static ProviderResult Good(WeatherProviderId id) =>
        ForecastAggregationTests.Result(
            id,
            TimeAligner.CreateGrid(ForecastAggregationTests.Location, [], ForecastAggregationTests.Now)
                .Slots.Select(t => ForecastAggregationTests.Point(t, 10 + (int)id))
                .ToArray()
        );

    private static ForecastCollector Service(
        TimeProvider clock,
        IEnumerable<IWeatherProvider> providers,
        IConfirmedLocationReader? reader = null,
        ILogger<ForecastCollector>? logger = null
    ) =>
        new(
            reader ?? new Reader(),
            providers,
            new(Normalizer, new(Normalizer)),
            clock,
            Options.Create(new ForecastOptions()),
            logger ?? NullLogger<ForecastCollector>.Instance
        );

    private sealed class Reader : IConfirmedLocationReader
    {
        public Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<LocationRef?>(ForecastAggregationTests.Location);
    }

    private sealed class Provider(WeatherProviderId id, Func<CancellationToken, Task<ProviderResult>> get)
        : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities => Good(id).Forecast!.Capabilities;

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken) =>
            get(cancellationToken);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AllProvidersStartBeforeAnyCompletesAndFailuresDoNotDestroyOtherResults(int failures)
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var entered = 0;
        var allEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, async ct =>
            {
                if (Interlocked.Increment(ref entered) == 4)
                    allEntered.SetResult();
                await release.Task.WaitAsync(ct);
                return (int)id < failures ? ProviderResult.Fail(id, ProviderFailure.NetworkError) : Good(id);
            }))
            .ToArray();
        var pending = Service(clock, sources).GetAsync(ForecastAggregationTests.Location.LocationId, default);
        await allEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();
        if (failures == 4)
            Assert.Equal(ForecastError.Unavailable, (await Assert.ThrowsAsync<ForecastException>(() => pending)).Error);
        else
        {
            var result = await pending;
            Assert.Equal(4 - failures, result.Points[0].Metrics[WeatherMetric.Temperature].SourceCount);
            Assert.Equal(failures, result.ProviderResults.Count(p => !p.ForecastAvailable));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedDeadlineAndCallerCancellationAreDifferentAndNeverAccumulateFourTimeouts(
        bool callerCancelled
    )
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var entered = 0;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, async ct =>
            {
                if (Interlocked.Increment(ref entered) == 4)
                    barrier.TrySetResult();
                if (id == WeatherProviderId.OpenMeteo)
                    return Good(id);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return Good(id);
            }))
            .ToArray();
        using var cancel = new CancellationTokenSource();
        var pending = Service(clock, sources).GetAsync(ForecastAggregationTests.Location.LocationId, cancel.Token);
        await barrier.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (callerCancelled)
            cancel.Cancel();
        else
            clock.Advance(TimeSpan.FromSeconds(7));
        if (callerCancelled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        else
        {
            var packet = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(3, packet.ProviderResults.Count(r => r.Failure == ProviderFailure.Timeout));
            Assert.All(packet.Points, p => Assert.Equal(1, p.Metrics[WeatherMetric.Temperature].SourceCount));
            Assert.Equal(TimeSpan.FromSeconds(7), packet.AggregatedAtUtc - packet.CollectionStartedAtUtc);
        }
    }

    [Fact]
    public async Task UncooperativeProviderCannotHoldResponseAndLateFaultIsObserved()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var delayed = new TaskCompletionSource<ProviderResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, _ =>
            {
                if (id != WeatherProviderId.MetNorway)
                    return Task.FromResult(Good(id));
                entered.SetResult();
                return delayed.Task;
            }))
            .ToArray();
        var log = new FaultLogger();
        var pending = Service(clock, sources, logger: log)
            .GetAsync(ForecastAggregationTests.Location.LocationId, default);
        await entered.Task;
        clock.Advance(TimeSpan.FromSeconds(7));
        var packet = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(
            ProviderFailure.Timeout,
            packet.ProviderResults.Single(p => p.Provider == WeatherProviderId.MetNorway).Failure
        );
        delayed.SetException(new InvalidOperationException("late programming fault fixture"));
        await log.Observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ProgrammingFaultIsNotMaskedAsExpectedWeatherFailure()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, _ =>
                id == WeatherProviderId.OpenMeteo
                    ? throw new InvalidOperationException("programming fixture")
                    : Task.FromResult(Good(id))
            ));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service(clock, sources).GetAsync(ForecastAggregationTests.Location.LocationId, default)
        );
    }

    [Fact]
    public async Task SuccessfulHttpWithoutTemperatureIsUnavailable()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, _ =>
            {
                var r = Good(id);
                return Task.FromResult(
                    r with
                    {
                        Forecast = r.Forecast! with
                        {
                            Points = r.Forecast.Points.Select(p => p with { TemperatureC = null }).ToArray(),
                        },
                    }
                );
            }));
        Assert.Equal(
            ForecastError.Unavailable,
            (
                await Assert.ThrowsAsync<ForecastException>(() =>
                    Service(clock, sources).GetAsync(ForecastAggregationTests.Location.LocationId, default)
                )
            ).Error
        );
    }

    [Fact]
    public async Task SlowLocationLookupSharesTheEightSecondBudgetWithWeatherCollection()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new FunctionalReader(async ct =>
        {
            started.SetResult();
            await Task.Delay(TimeSpan.FromSeconds(2), clock, ct);
            return ForecastAggregationTests.Location;
        });
        var providerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, async ct =>
            {
                if (Interlocked.Increment(ref count) == 4)
                    providerStarted.SetResult();
                if (id == WeatherProviderId.OpenMeteo)
                    return Good(id);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return Good(id);
            }))
            .ToArray();
        var pending = Service(clock, sources, reader).GetAsync(ForecastAggregationTests.Location.LocationId, default);
        await started.Task;
        clock.Advance(TimeSpan.FromSeconds(2));
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMilliseconds(5500));
        var packet = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, packet.ProviderResults.Count(r => r.Failure == ProviderFailure.Timeout));
        Assert.Equal(TimeSpan.FromMilliseconds(7500), packet.AggregatedAtUtc - packet.CollectionStartedAtUtc);
    }

    [Fact]
    public async Task UnresponsiveLocationLookupCannotExceedTotalDeadline()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new FunctionalReader(async ct =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        });
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, _ => throw new InvalidOperationException("must not reach providers")));
        var pending = Service(clock, sources, reader).GetAsync(ForecastAggregationTests.Location.LocationId, default);
        await entered.Task;
        clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal(ForecastError.Unavailable, (await Assert.ThrowsAsync<ForecastException>(() => pending)).Error);
    }

    [Fact]
    public async Task FaultCancellationCompletesCallbacksAndPreservesAggregatedCallbackErrors()
    {
        var clock = new FakeTimeProvider(ForecastAggregationTests.Now);
        var callbacks = 0;
        var sources = Enum.GetValues<WeatherProviderId>()
            .Select(id => new Provider(id, token =>
            {
                token.Register(() =>
                {
                    Interlocked.Increment(ref callbacks);
                    if (id == WeatherProviderId.OpenWeather)
                        throw new InvalidOperationException("callback fixture");
                });
                return id == WeatherProviderId.OpenMeteo
                    ? Task.FromException<ProviderResult>(new InvalidOperationException("provider fixture"))
                    : Task.FromResult(Good(id));
            }))
            .ToArray();
        var error = await Assert.ThrowsAsync<AggregateException>(() =>
            Service(clock, sources).GetAsync(ForecastAggregationTests.Location.LocationId, default)
        );
        Assert.Equal(4, callbacks);
        Assert.Contains(error.InnerExceptions, e => e.Message == "callback fixture");
    }

    private sealed class FunctionalReader(Func<CancellationToken, Task<LocationRef?>> read) : IConfirmedLocationReader
    {
        public Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken ct) => read(ct);
    }

    private sealed class FaultLogger : ILogger<ForecastCollector>
    {
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel level) => true;

        public void Log<TState>(
            LogLevel level,
            EventId id,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (level == LogLevel.Error)
                Observed.TrySetResult();
        }
    }
}
