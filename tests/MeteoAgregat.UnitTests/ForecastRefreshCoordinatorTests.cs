using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.UnitTests;

public sealed class ForecastRefreshCoordinatorTests
{
    private sealed class Lifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource stop = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => stop.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => stop.Cancel();

        public void Dispose() => stop.Dispose();
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task HundredSameKeyWaitersShareOneExecutionAndCancellationIsLocal()
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions()),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var gate = Gate();
        var calls = 0;
        var cancelled = false;
        var packet = ForecastCacheTests.Packet();

        async Task<ForecastPacket> Refresh(CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            using var registration = ct.Register(() => cancelled = true);
            await gate.Task.WaitAsync(ct);
            return packet;
        }

        using var waiter = new CancellationTokenSource();
        var first = coordinator.RunAsync("same", Refresh, TimeSpan.FromSeconds(8), waiter.Token);
        var pending = Enumerable
            .Range(0, 99)
            .Select(_ => coordinator.RunAsync("same", Refresh, TimeSpan.FromSeconds(8), default))
            .ToArray();
        waiter.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(cancelled);
        Assert.Equal(1, calls);
        Assert.Equal(1, coordinator.ActiveCount);
        gate.SetResult();
        var packets = await Task.WhenAll(pending);
        Assert.All(packets, p => Assert.Same(packet, p));
        Assert.Equal(0, coordinator.ActiveCount);
    }

    [Fact]
    public async Task HundredDistinctKeysRespectCapacityAndRemainIndependent()
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions { MaxConcurrentRefreshKeys = 4 }),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var gate = Gate();
        var calls = 0;
        var results = new List<Task<ForecastPacket>>();
        var rejected = 0;
        for (var i = 0; i < 100; i++)
        {
            try
            {
                results.Add(
                    coordinator.RunAsync(
                        "key" + i,
                        async ct =>
                        {
                            Interlocked.Increment(ref calls);
                            await gate.Task.WaitAsync(ct);
                            return ForecastCacheTests.Packet();
                        },
                        TimeSpan.FromSeconds(8),
                        default
                    )
                );
            }
            catch (ForecastException)
            {
                rejected++;
            }
        }

        Assert.Equal(4, calls);
        Assert.Equal(96, rejected);
        Assert.Equal(4, coordinator.ActiveCount);
        gate.SetResult();
        await Task.WhenAll(results);
        Assert.Equal(0, coordinator.ActiveCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(100)]
    public async Task CancellingAnyNumberOfWaitersDoesNotCancelBoundedRefresh(int cancelledCount)
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions()),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var gate = Gate();
        using var cancellation = new CancellationTokenSource();
        var completed = Gate();
        var tasks = Enumerable
            .Range(0, 100)
            .Select(i =>
                coordinator.RunAsync(
                    "one",
                    async ct =>
                    {
                        await gate.Task.WaitAsync(ct);
                        completed.SetResult();
                        return ForecastCacheTests.Packet();
                    },
                    TimeSpan.FromSeconds(8),
                    i < cancelledCount ? cancellation.Token : default
                )
            )
            .ToArray();
        cancellation.Cancel();
        gate.SetResult();
        for (var i = 0; i < tasks.Length; i++)
            if (i < cancelledCount)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tasks[i]);
            else
                await tasks[i];
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await coordinator.StopAsync(default);
        Assert.Equal(0, coordinator.ActiveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureOrDeadlineReleasesStateAndAllowsLaterAttempt(bool timeout)
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions()),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var entered = Gate();
        var pending = coordinator.RunAsync(
            "failure",
            async ct =>
            {
                entered.SetResult();
                if (timeout)
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                throw new ForecastException(ForecastError.Unavailable);
            },
            TimeSpan.FromSeconds(8),
            default
        );
        await entered.Task;
        if (timeout)
            clock.Advance(TimeSpan.FromSeconds(8));
        await Assert.ThrowsAsync<ForecastException>(() => pending);
        Assert.Equal(0, coordinator.ActiveCount);
        await Assert.ThrowsAsync<ForecastException>(() =>
            coordinator.RunAsync(
                "failure",
                _ => Task.FromResult(ForecastCacheTests.Packet()),
                TimeSpan.FromSeconds(8),
                default
            )
        );
        clock.Advance(TimeSpan.FromSeconds(2));
        await coordinator.RunAsync(
            "failure",
            _ => Task.FromResult(ForecastCacheTests.Packet()),
            TimeSpan.FromSeconds(8),
            default
        );
        Assert.Equal(0, coordinator.ActiveCount);
        Assert.Equal(0, coordinator.FailureCount);
    }

    [Fact]
    public async Task ShutdownCancelsSharedOperationAndObservesItsCompletion()
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions()),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var entered = Gate();
        var pending = coordinator.RunAsync(
            "stop",
            async ct =>
            {
                entered.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return ForecastCacheTests.Packet();
            },
            TimeSpan.FromSeconds(8),
            default
        );
        await entered.Task;
        await coordinator.StopAsync(default);
        await Assert.ThrowsAsync<ForecastException>(() => pending);
        Assert.Equal(0, coordinator.ActiveCount);
        await Assert.ThrowsAsync<ForecastException>(() =>
            coordinator.RunAsync(
                "after-stop",
                _ => Task.FromResult(ForecastCacheTests.Packet()),
                TimeSpan.FromSeconds(8),
                default
            )
        );
    }

    [Fact]
    public async Task UnpersistedSqlFailureUsesBoundedBackoffInsteadOfRetryStorm()
    {
        var clock = new FakeTimeProvider(ForecastCacheTests.Now);
        using var life = new Lifetime();
        using var coordinator = new ForecastRefreshCoordinator(
            clock,
            Options.Create(new ForecastCacheOptions()),
            life,
            NullLogger<ForecastRefreshCoordinator>.Instance
        );
        var calls = 0;
        Task<ForecastPacket> Refresh(CancellationToken _)
        {
            calls++;
            return Task.FromResult(ForecastCacheTests.Packet() with
            {
                Warnings = ["forecast_cache_unavailable"]
            });
        }

        var p = await coordinator.RunAsync("sql-failure", Refresh, TimeSpan.FromSeconds(8), default);
        Assert.False(p.CachePersisted);
        await Assert.ThrowsAsync<ForecastException>(() =>
            coordinator.RunAsync("sql-failure", Refresh, TimeSpan.FromSeconds(8), default)
        );
        Assert.Equal(1, calls);
        Assert.Equal(0, coordinator.ActiveCount);
        clock.Advance(TimeSpan.FromSeconds(2));
        await coordinator.RunAsync("sql-failure", Refresh, TimeSpan.FromSeconds(8), default);
        Assert.Equal(2, calls);
    }
}
