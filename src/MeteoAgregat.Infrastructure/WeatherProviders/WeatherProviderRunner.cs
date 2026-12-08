using System.Diagnostics;
using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

public sealed class WeatherProviderException(
    ProviderFailure failure,
    int? status = null,
    DateTimeOffset? retryAt = null
) : Exception("Weather provider operation failed.")
{
    public ProviderFailure Failure { get; } = failure;
    public int? Status { get; } = status;
    public DateTimeOffset? RetryAt { get; } = retryAt;
}

// Виконання адаптера обмежується строком і завершується узгодженим результатом джерела.
public sealed class WeatherProviderRunner(
    TimeProvider clock,
    IOptions<WeatherHttpOptions> options,
    ILogger<WeatherProviderRunner> logger
)
{
    public async Task<ProviderResult> RunAsync(
        WeatherProviderId id,
        WeatherRequest request,
        Func<CancellationToken, Task<ProviderResult>> operation,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        var budgetStarted = clock.GetTimestamp();
        var budget = TimeSpan.FromSeconds(options.Value.TimeoutSeconds);
        ProviderResult result;
        // Окремий строк джерела поєднується зі скасуванням усього збору прогнозу.
        using var deadline = new CancellationTokenSource(budget, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (request.AltitudeMeters is < -500 or > 10000)
                throw new WeatherProviderException(ProviderFailure.InvalidRequest);
            result = await operation(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            result = ProviderResult.Fail(
                id,
                cancellationToken.IsCancellationRequested ? ProviderFailure.Cancelled : ProviderFailure.Timeout
            );
        }
        // Очікувана відмова джерела перетворюється на типізований результат збору.
        catch (WeatherProviderException exception)
        {
            result = ProviderResult.Fail(id, exception.Failure, exception.Status, exception.RetryAt);
        }
        catch (JsonException)
        {
            result = ProviderResult.Fail(id, ProviderFailure.InvalidPayload);
        }
        catch (HttpRequestException exception)
        {
            result = ProviderResult.Fail(
                id,
                exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded
                    ? ProviderFailure.ResponseTooLarge
                    : ProviderFailure.NetworkError
            );
        }
        catch (IOException)
        {
            result = ProviderResult.Fail(id, ProviderFailure.NetworkError);
        }

        if (cancellationToken.IsCancellationRequested)
            result = ProviderResult.Fail(id, ProviderFailure.Cancelled);
        else if (deadline.IsCancellationRequested || clock.GetElapsedTime(budgetStarted) >= budget)
            result = ProviderResult.Fail(id, ProviderFailure.Timeout);

        var level = result.IsSuccess ? LogLevel.Information : LogLevel.Warning;
        if (logger.IsEnabled(level))
            logger.Log(
                level,
                "Weather {Provider}: {Status}/{Failure}, HTTP {HttpStatus}, {DurationMs}ms; TraceId {TraceId}",
                id,
                result.Status,
                result.Failure,
                result.HttpStatusCode,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                Activity.Current?.Id
            );
        return result;
    }
}
