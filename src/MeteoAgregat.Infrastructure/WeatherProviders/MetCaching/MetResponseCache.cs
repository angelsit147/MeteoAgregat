using System.Globalization;
using System.Text;
using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;

// Кеш MET координує HTTP-перевірку, збережений стан і дозволений час наступної спроби.
public sealed class MetResponseCache(
    IMetResponseStore store,
    WeatherHttp http,
    MetNorwayMapper mapper,
    TimeProvider clock,
    IOptions<MetCacheOptions> options,
    IOptions<WeatherHttpOptions> httpOptions,
    ILogger<MetResponseCache> logger
) : IDisposable
{
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly Dictionary<MetCacheKey, MetCacheEntry> memory = [];
    private int pending;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    public async Task<ProviderResult> GetAsync(
        WeatherRequest request,
        HttpClient client,
        string userAgent,
        CancellationToken cancellationToken
    )
    {
        if (Interlocked.Increment(ref pending) > httpOptions.Value.MaxPendingRequests)
        {
            Interlocked.Decrement(ref pending);
            throw new WeatherProviderException(ProviderFailure.Busy);
        }

        var entered = false;
        try
        {
            // Операції MET серіалізуються в межах процесу для узгодження збережених обмежень.
            await serial.WaitAsync(cancellationToken);
            entered = true;
            return await GetSerialAsync(request, client, userAgent, cancellationToken);
        }
        finally
        {
            if (entered)
                serial.Release();
            Interlocked.Decrement(ref pending);
        }
    }

    private async Task<ProviderResult> GetSerialAsync(
        WeatherRequest request,
        HttpClient client,
        string userAgent,
        CancellationToken ct
    )
    {
        var key = MetCacheKey.From(request);
        var fromMemory = memory.TryGetValue(key, out var entry);
        try
        {
            var persisted = await store.ReadAsync(key, ct);
            entry ??= persisted;
        }
        catch (MetCacheStoreException)
        {
            if (entry is null)
                throw new WeatherProviderException(ProviderFailure.CacheUnavailable);
            logger.LogWarning("MET SQL read unavailable; only known in-process cache metadata may be used.");
        }

        var now = clock.GetUtcNow();
        // Незавершений попередній запит потребує відновлення стану без сліпого повтору.
        if (entry?.RequestPending == true)
            throw new WeatherProviderException(ProviderFailure.CacheRecoveryRequired);
        if (entry is not null)
        {
            var reference = entry.LastRequestAtUtc
                ?? (
                    entry.LastFailure == ProviderFailure.None
                    && entry.LastHttpStatus is 200 or 304
                    && entry.DownloadedAtUtc <= entry.ValidatedAtUtc
                        ? entry.ValidatedAtUtc
                        : null
                );
            if (reference is null || reference > now)
                throw new WeatherProviderException(ProviderFailure.CacheRecoveryRequired);
            var next = NextAllowed(reference.Value, entry.HttpExpiresAtUtc, entry.NextAllowedAtUtc);
            if (entry.LastRequestAtUtc != reference || entry.NextAllowedAtUtc != next)
                entry = entry with
                {
                    LastRequestAtUtc = reference,
                    NextAllowedAtUtc = next,
                    Persisted = false
                };
        }

        if (entry is not null && !entry.Persisted)
        {
            entry = await PersistAsync(entry, ct);
            Remember(entry);
        }

        var bodyUsable = entry is not null && HasUsableBody(entry, request);
        if (entry?.IsFresh(now) == true && bodyUsable)
        {
            if (now - entry.LastAccessedAtUtc >= TimeSpan.FromMinutes(1))
                entry = await PersistAsync(entry with
                {
                    LastAccessedAtUtc = now,
                    Persisted = false
                }, ct);
            Remember(entry);
            return ToResult(entry, request, fromMemory ? WeatherTransport.MemoryCache : WeatherTransport.SqlCache);
        }

        // Прострочене тіло не використовується до дозволеного часу нового запиту.
        if (entry?.NextAllowedAtUtc > now)
            throw new WeatherProviderException(
                entry.LastFailure == ProviderFailure.None ? ProviderFailure.RefreshDeferred : entry.LastFailure,
                entry.LastFailure == ProviderFailure.None ? null : entry.LastHttpStatus,
                entry.NextAllowedAtUtc
            );
        EnsureSlot(key);
        var baseline = entry ?? new MetCacheEntry(key);
        // Маркер незавершеного запиту зберігається до фактичного звернення до MET.
        var marker = baseline with
        {
            RequestPending = true,
            NextAllowedAtUtc = DateTimeOffset.MaxValue,
            LastAccessedAtUtc = now,
            LastFailure = ProviderFailure.CacheProtocolError,
        };

        try
        {
            await store.SaveAsync(marker, ct);
        }
        catch (MetCacheStoreException exception)
        {
            throw new WeatherProviderException(
                exception.CapacityExceeded ? ProviderFailure.CacheCapacity : ProviderFailure.CacheUnavailable
            );
        }

        Remember(marker);
        WeatherHttpHeaders? observed = null;
        DateTimeOffset? responseCompletedAt = null;
        string? protocolReason = null;
        MetCacheEntry? completed = null;
        try
        {
            var uri = string.Create(
                CultureInfo.InvariantCulture,
                $"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={request.Coordinates.Latitude:F4}&lon={request.Coordinates.Longitude:F4}"
            );
            if (request.AltitudeMeters.HasValue)
                uri += "&altitude=" + key.AltitudeKey;
            using var message = new HttpRequestMessage(HttpMethod.Get, uri);
            message.Headers.UserAgent.ParseAdd(userAgent);
            message.Headers.Accept.ParseAdd("application/json");
            if (bodyUsable && baseline.LastModified is not null)
                message.Headers.TryAddWithoutValidation("If-Modified-Since", baseline.LastModified);
            var response = await http.FetchAsync(client, WeatherProviderId.MetNorway, message, ct, headers =>
                observed = headers
            );
            var h = response.Headers;
            var downloaded = response.CompletedAtUtc;
            responseCompletedAt = downloaded;
            protocolReason = h.FreshnessRejectionReason
                ?? (
                    h.ExpiresAtUtc is null ? "expires_missing_or_invalid"
                    : h.ResponseDate > downloaded.AddMinutes(5) ? "date_in_future"
                    : h.ExpiresAtUtc <= downloaded
                        ? (h.ExpiresAtUtc > h.ReceivedAtUtc ? "expires_elapsed_during_body" : "expires_not_future")
                    : h.FreshUntilUtc is null ? "freshness_unknown"
                    : h.FreshUntilUtc <= downloaded
                        ? (h.FreshUntilUtc > h.ReceivedAtUtc ? "freshness_elapsed_during_body" : "freshness_not_future")
                    : null
                );
            if (protocolReason is not null)
                throw new WeatherProviderException(ProviderFailure.CacheProtocolError, h.Status);
            // Відповідь 304 підтверджує лише вже наявне придатне представлення.
            if (h.Status == 304)
            {
                if (!bodyUsable || baseline.LastModified is null)
                {
                    protocolReason = "not_modified_without_usable_representation";
                    throw new WeatherProviderException(ProviderFailure.CacheProtocolError, 304);
                }

                completed = baseline with
                {
                    ValidatedAtUtc = downloaded,
                    HttpExpiresAtUtc = h.ExpiresAtUtc,
                    FreshUntilUtc = h.FreshUntilUtc,
                    LastModified = h.LastModified ?? baseline.LastModified,
                    ResponseDateAtUtc = h.ResponseDate,
                    ResponseAgeSeconds = h.AgeSeconds,
                    LastRequestAtUtc = downloaded,
                    NextAllowedAtUtc = NextAllowed(downloaded, h.ExpiresAtUtc, baseline.NextAllowedAtUtc),
                    LastAccessedAtUtc = downloaded,
                    LastHttpStatus = 304,
                    LastFailure = ProviderFailure.None,
                    RequestPending = false,
                    Persisted = false,
                };
            }
            else
            {
                var source = new ForecastSourceMetadata(
                    downloaded,
                    downloaded,
                    null,
                    h.FreshUntilUtc,
                    h.LastModified,
                    WeatherTransport.Download,
                    h.Status
                );
                var validated = mapper.Map(response.Body, request, source);
                if (!validated.IsSuccess)
                    throw new WeatherProviderException(validated.Failure, h.Status);
                completed = new(key)
                {
                    BodyJson = Utf8.GetString(response.Body),
                    LastModified = h.LastModified,
                    HttpExpiresAtUtc = h.ExpiresAtUtc,
                    FreshUntilUtc = h.FreshUntilUtc,
                    IssuedAtUtc = validated.Forecast!.Source.ProviderIssuedAtUtc,
                    DownloadedAtUtc = downloaded,
                    ValidatedAtUtc = downloaded,
                    ResponseDateAtUtc = h.ResponseDate,
                    ResponseAgeSeconds = h.AgeSeconds,
                    LastRequestAtUtc = downloaded,
                    NextAllowedAtUtc = NextAllowed(downloaded, h.ExpiresAtUtc, baseline.NextAllowedAtUtc),
                    LastAccessedAtUtc = downloaded,
                    LastHttpStatus = h.Status,
                    RequestPending = false,
                    Persisted = false,
                };
            }

            Remember(completed);
            completed = await PersistAsync(completed, ct);
            Remember(completed);
            ct.ThrowIfCancellationRequested();
            return ToResult(
                completed,
                request,
                h.Status == 304 ? WeatherTransport.Revalidated : WeatherTransport.Download
            );
        }
        catch (Exception exception)
            when (exception
                    is WeatherProviderException
                        or JsonException
                        or HttpRequestException
                        or IOException
                        or OperationCanceledException
                        or DecoderFallbackException
            )
        {
            if (completed is not null)
            {
                Remember(completed);
                throw;
            }

            var failure = exception switch
            {
                WeatherProviderException expected => expected.Failure,
                OperationCanceledException => ProviderFailure.NetworkError,
                JsonException or DecoderFallbackException => ProviderFailure.InvalidPayload,
                HttpRequestException { HttpRequestError: HttpRequestError.ConfigurationLimitExceeded } =>
                    ProviderFailure.ResponseTooLarge,
                _ => ProviderFailure.NetworkError,
            };
            var retryAt = clock
                .GetUtcNow()
                .AddSeconds(httpOptions.Value.BackoffSeconds)
                .AddMilliseconds(Random.Shared.Next(httpOptions.Value.BackoffJitterMs + 1));
            if (observed?.ExpiresAtUtc > retryAt)
                retryAt = observed.ExpiresAtUtc.Value;
            if (exception is WeatherProviderException { RetryAt: { } declared } && declared > retryAt)
                retryAt = declared;
            var failedAt = clock.GetUtcNow();
            retryAt = NextAllowed(
                failedAt,
                baseline.HttpExpiresAtUtc,
                retryAt > baseline.NextAllowedAtUtc ? retryAt : baseline.NextAllowedAtUtc
            );
            if (failure == ProviderFailure.CacheProtocolError)
                logger.LogWarning(
                    "MET cache protocol failure: HTTP {Status}, Expires {Expires}, FreshUntil {FreshUntil}, Date {Date}, Age {Age}, Reason {Reason}, ReceivedAt {ReceivedAt}, CompletedAt {CompletedAt}, NextAllowed {NextAllowed}, CacheControl {CacheControl}.",
                    observed?.Status,
                    observed?.ExpiresAtUtc,
                    observed?.FreshUntilUtc,
                    observed?.ResponseDate,
                    observed?.AgeSeconds,
                    protocolReason ?? "cache_protocol_error",
                    observed?.ReceivedAtUtc,
                    responseCompletedAt,
                    retryAt,
                    observed?.CacheControl
                );
            var failed = baseline with
            {
                RequestPending = false,
                LastFailure = failure,
                LastRequestAtUtc = failedAt,
                LastHttpStatus = (exception as WeatherProviderException)?.Status ?? observed?.Status,
                NextAllowedAtUtc = retryAt,
                LastAccessedAtUtc = failedAt,
                Persisted = false,
            };
            Remember(failed);

            if (!ct.IsCancellationRequested)
                Remember(await PersistAsync(failed, ct));
            if (exception is JsonException or DecoderFallbackException)
                throw new WeatherProviderException(ProviderFailure.InvalidPayload, observed?.Status, retryAt);
            if (exception is WeatherProviderException expectedFailure)
                throw new WeatherProviderException(expectedFailure.Failure, expectedFailure.Status, retryAt);
            throw;
        }
    }

    private ProviderResult ToResult(MetCacheEntry entry, WeatherRequest request, WeatherTransport transport)
    {
        if (!entry.HasCompatibleBody)
            throw new WeatherProviderException(ProviderFailure.CacheProtocolError);
        return mapper.Map(
            Utf8.GetBytes(entry.BodyJson!),
            request,
            new(
                entry.DownloadedAtUtc!.Value,
                entry.ValidatedAtUtc!.Value,
                entry.IssuedAtUtc,
                entry.FreshUntilUtc,
                entry.LastModified,
                transport,
                entry.LastHttpStatus,
                entry.Persisted,
                entry.HttpExpiresAtUtc,
                entry.ResponseDateAtUtc,
                entry.ResponseAgeSeconds,
                entry.NextAllowedAtUtc
            )
        );
    }

    // Час повтору є максимумом мінімального інтервалу, Expires і попередніх обмежень.
    private DateTimeOffset NextAllowed(DateTimeOffset reference, DateTimeOffset? expires, DateTimeOffset previous)
    {
        var interval = TimeSpan.FromMinutes(options.Value.MinimumRequestIntervalMinutes);
        var minimum = reference > DateTimeOffset.MaxValue - interval ? DateTimeOffset.MaxValue : reference + interval;
        return new[] { minimum, expires ?? DateTimeOffset.MinValue, previous }.Max();
    }

    // Збережене тіло повторно проходить нормалізацію для перевірки його придатності.
    private bool HasUsableBody(MetCacheEntry entry, WeatherRequest request)
    {
        if (!entry.HasCompatibleBody)
            return false;
        try
        {
            return ToResult(entry, request, WeatherTransport.SqlCache).IsSuccess;
        }
        catch (Exception exception)
            when (exception is WeatherProviderException or JsonException or EncoderFallbackException)
        {
            return false;
        }
    }

    private async Task<MetCacheEntry> PersistAsync(MetCacheEntry entry, CancellationToken ct)
    {
        try
        {
            await store.SaveAsync(entry, ct);
            return entry with
            {
                Persisted = true
            };
        }
        catch (MetCacheStoreException)
        {
            logger.LogWarning(
                "MET SQL write unavailable; bounded memory retains actual headers. Restart without recovered state fails closed."
            );
            return entry with
            {
                Persisted = false
            };
        }
    }

    private void EnsureSlot(MetCacheKey key)
    {
        if (memory.ContainsKey(key) || memory.Count < options.Value.MaxEntries)
            return;
        var now = clock.GetUtcNow();
        // Витісняється лише збережений запис без незавершеного запиту й активної паузи.
        var candidate = memory
            .Where(x => x.Value.Persisted && !x.Value.RequestPending && x.Value.NextAllowedAtUtc <= now)
            .OrderBy(x => x.Value.LastAccessedAtUtc)
            .Select(x => (MetCacheKey?)x.Key)
            .FirstOrDefault();
        if (candidate is null)
            throw new WeatherProviderException(ProviderFailure.CacheCapacity);
        memory.Remove(candidate.Value);
    }

    private void Remember(MetCacheEntry entry)
    {
        EnsureSlot(entry.Key);
        memory[entry.Key] = entry;
    }

    public void Dispose() => serial.Dispose();
}
