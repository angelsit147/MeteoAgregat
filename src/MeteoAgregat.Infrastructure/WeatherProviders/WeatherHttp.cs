using System.Globalization;
using System.Net;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

public sealed record WeatherHttpHeaders(
    int Status,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? FreshUntilUtc,
    string? LastModified,
    DateTimeOffset? ResponseDate,
    int? AgeSeconds,
    string? FreshnessRejectionReason = null,
    string? CacheControl = null
);

public sealed record WeatherHttpResponse(byte[] Body, WeatherHttpHeaders Headers, DateTimeOffset CompletedAtUtc);

// Спільний HTTP-виконавець контролює заголовки актуальності, розмір і категорію відмови.
public sealed class WeatherHttp(TimeProvider clock, WeatherRequestGate gate, IOptions<WeatherHttpOptions> options)
{
    public async Task<WeatherHttpResponse> FetchAsync(
        HttpClient client,
        WeatherProviderId id,
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        Action<WeatherHttpHeaders>? onHeaders = null,
        Func<byte[], ProviderFailure?>? classifyError = null
    )
    {
        using var lease = await gate.EnterAsync(id, cancellationToken);
        try
        {
            var active = request;
            for (var redirects = 0; ; redirects++)
            {
                var started = clock.GetUtcNow();
                using var response = await client.SendAsync(
                    active,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken
                );
                if (
                    response.StatusCode
                    is HttpStatusCode.MovedPermanently
                        or HttpStatusCode.Redirect
                        or HttpStatusCode.TemporaryRedirect
                        or HttpStatusCode.PermanentRedirect
                )
                {
                    // Перенаправлення дозволені лише для обмеженого HTTPS-шляху MET Norway.
                    if (id != WeatherProviderId.MetNorway || redirects >= 3 || response.Headers.Location is null)
                        throw new WeatherProviderException(
                            ProviderFailure.UpstreamUnavailable,
                            (int)response.StatusCode
                        );
                    if (
                        !Uri.TryCreate(active.RequestUri, response.Headers.Location, out var target)
                        || target.Scheme != "https"
                        || target.Host != "api.met.no"
                        || !target.IsDefaultPort
                        || target.UserInfo.Length != 0
                        || !target.AbsolutePath.StartsWith(
                            "/weatherapi/locationforecast/2.0/",
                            StringComparison.Ordinal
                        )
                    )
                        throw new WeatherProviderException(
                            ProviderFailure.UpstreamUnavailable,
                            (int)response.StatusCode
                        );
                    var next = new HttpRequestMessage(HttpMethod.Get, target);
                    foreach (var header in request.Headers)
                        next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    if (!ReferenceEquals(active, request))
                        active.Dispose();
                    active = next;
                    await gate.PaceAsync(id, cancellationToken);
                    continue;
                }

                try
                {
                    var now = clock.GetUtcNow();
                    if (
                        response.StatusCode != HttpStatusCode.OK
                        && !(id == WeatherProviderId.MetNorway && response.StatusCode == HttpStatusCode.NotModified)
                    )
                    {
                        var failure = response.StatusCode switch
                        {
                            HttpStatusCode.BadRequest => ProviderFailure.InvalidRequest,
                            HttpStatusCode.Unauthorized => ProviderFailure.Unauthorized,
                            HttpStatusCode.Forbidden => ProviderFailure.Forbidden,
                            HttpStatusCode.TooManyRequests => ProviderFailure.RateLimited,
                            _ => ProviderFailure.UpstreamUnavailable,
                        };
                        var retry = response.Headers.RetryAfter;
                        if (classifyError is not null && response.Content.Headers.ContentLength is null or <= 16384)
                        {
                            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                            var buffer = new byte[16385];
                            var size = 0;
                            while (size < buffer.Length)
                            {
                                var read = await stream.ReadAsync(buffer.AsMemory(size), cancellationToken);
                                if (read == 0)
                                    break;
                                size += read;
                            }

                            if (size <= 16384)
                                failure = classifyError(buffer[..size]) ?? failure;
                        }

                        DateTimeOffset? until = retry?.Date;
                        if (retry?.Delta is { } delta && delta > TimeSpan.Zero)
                            until = delta > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delta;
                        var errorExpires = response.Content.Headers.Expires?.ToUniversalTime();
                        if (errorExpires > (until ?? now))
                            until = errorExpires;
                        onHeaders?.Invoke(
                            new((int)response.StatusCode, now, errorExpires, null, null, response.Headers.Date, null)
                        );
                        throw new WeatherProviderException(failure, (int)response.StatusCode, until);
                    }

                    var expires = response.Content.Headers.Expires?.ToUniversalTime();
                    var date = response.Headers.Date?.ToUniversalTime();
                    var age = response.Headers.Age;
                    var cache = response.Headers.CacheControl;
                    string? rejection = null;
                    DateTimeOffset? fresh = expires;
                    if (age is { TotalSeconds: < 0 or > int.MaxValue })
                        rejection = "age_out_of_range";
                    else if (response.Headers.Contains("Age") && age is null)
                        rejection = "age_invalid";
                    else if (response.Headers.Contains("Date") && date is null)
                        rejection = "date_invalid";
                    else if (response.Headers.Contains("Cache-Control") && cache is null)
                        rejection = "cache_control_invalid";
                    else if (cache?.NoStore == true)
                        rejection = "cache_control_no_store";
                    else if (cache?.NoCache == true)
                        rejection = "cache_control_no_cache";
                    else if (cache?.Private == true)
                        rejection = "cache_control_private";
                    else if (
                        !date.HasValue && (age.HasValue || cache?.MaxAge is not null || cache?.SharedMaxAge is not null)
                    )
                        rejection = "missing_date_for_freshness";
                    if (rejection is not null)
                        fresh = null;
                    else if (expires.HasValue && date.HasValue)
                    {
                        // Залишок актуальності враховує Date, Age, час передавання та Cache-Control.
                        var apparentAge = now > date ? now - date.Value : TimeSpan.Zero;
                        var correctedAge = age.GetValueOrDefault() + (now > started ? now - started : TimeSpan.Zero);
                        var lifetime = expires.Value - date.Value;

                        if (cache?.MaxAge is { } maxAge && maxAge < lifetime)
                            lifetime = maxAge;
                        if (cache?.SharedMaxAge is { } sharedAge && sharedAge < lifetime)
                            lifetime = sharedAge;
                        var remaining = lifetime - (apparentAge > correctedAge ? apparentAge : correctedAge);
                        if (remaining <= TimeSpan.Zero)
                            fresh = expires > now ? now : expires;
                        else if (remaining < expires.Value - now)
                            fresh = now.Add(remaining);
                    }

                    string? modified = null;
                    if (response.Content.Headers.TryGetValues("Last-Modified", out var values))
                    {
                        var candidates = values.Take(2).ToArray();
                        var value = candidates.Length == 1 ? candidates[0] : null;
                        if (
                            value?.Length <= 128
                            && DateTimeOffset.TryParseExact(
                                value,
                                "r",
                                CultureInfo.InvariantCulture,
                                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                out var parsed
                            )
                            && parsed <= now
                        )
                            modified = value;
                    }

                    var headers = new WeatherHttpHeaders(
                        (int)response.StatusCode,
                        now,
                        expires,
                        fresh,
                        modified,
                        date,
                        age is { TotalSeconds: >= 0 and <= int.MaxValue } ? (int)age.Value.TotalSeconds : null,
                        rejection,
                        cache is null
                            ? null
                            : string.Create(
                                CultureInfo.InvariantCulture,
                                $"public={cache.Public};private={cache.Private};no-cache={cache.NoCache};no-store={cache.NoStore};max-age={cache.MaxAge?.TotalSeconds};s-maxage={cache.SharedMaxAge?.TotalSeconds};must-revalidate={cache.MustRevalidate}"
                            )
                    );
                    onHeaders?.Invoke(headers);
                    if (response.StatusCode == HttpStatusCode.NotModified)
                        return new([], headers, clock.GetUtcNow());
                    var mediaType = response.Content.Headers.ContentType?.MediaType;
                    if (mediaType is not ("application/json" or "application/geo+json"))
                        throw new WeatherProviderException(ProviderFailure.InvalidPayload, (int)response.StatusCode);
                    if (response.Content.Headers.ContentLength > options.Value.MaxResponseBytes)
                        throw new WeatherProviderException(ProviderFailure.ResponseTooLarge, (int)response.StatusCode);
                    // Обмеження розміру застосовується також до відповіді без заголовка Content-Length.
                    await response.Content.LoadIntoBufferAsync(options.Value.MaxResponseBytes, cancellationToken);
                    var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                    return new(body, headers, clock.GetUtcNow());
                }
                finally
                {
                    if (!ReferenceEquals(active, request))
                        active.Dispose();
                }
            }
        }
        catch (WeatherProviderException exception)
        {
            var retryAt = gate.Block(id, exception.Failure, exception.Status, exception.RetryAt);
            throw new WeatherProviderException(exception.Failure, exception.Status, retryAt);
        }
        catch (Exception exception)
            when (exception is HttpRequestException or IOException or OperationCanceledException)
        {
            gate.Block(id, ProviderFailure.NetworkError, null);
            throw;
        }
    }
}
