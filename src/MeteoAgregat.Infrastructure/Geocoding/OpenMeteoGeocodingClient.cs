using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeteoAgregat.Core.Locations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Geocoding;

// Адаптер геокодування отримує й ранжує населені пункти за пошуковим текстом.
public sealed class OpenMeteoGeocodingClient(
    HttpClient http,
    GeocodingCache cache,
    IOptions<GeocodingOptions> options,
    ILogger<OpenMeteoGeocodingClient> logger
) : IGeocodingProvider
{
    private static readonly Uri Endpoint = new("https://geocoding-api.open-meteo.com/v1/");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        MaxDepth = 16,
        PropertyNameCaseInsensitive = true,
    };

    // Пошук поєднує короткочасний кеш, відбір кандидатів і обмежений резервний запит.
    public async Task<IReadOnlyList<LocationCandidate>> SearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (limit is < 1 or > 10)
            throw new LocationException(LocationError.InvalidRequest);
        var key = $"search:{limit}:{query}";
        if (cache.TryGet(key, out var cached))
            return cached;
        var started = Stopwatch.GetTimestamp();
        // Запас кандидатів потрібний для відбору населених пунктів і усунення повторів.
        var candidateCount = Math.Clamp(limit * 5, 30, 50);
        TimeSpan Remaining() => TimeSpan.FromSeconds(options.Value.TimeoutSeconds) - Stopwatch.GetElapsedTime(started);
        var results = await Candidates(query, candidateCount, Remaining(), cancellationToken);

        // За відсутності релевантної назви допускається один пошук із транслітерацією.
        var complete = true;
        if (
            !results.Any(x => !x.District && UkrainianSearchText.MatchRank(x.Location.Name, query) <= 1)
            && UkrainianSearchText.Alternative(query) is { } alternative
        )
        {
            try
            {
                results.AddRange(await Candidates(alternative, candidateCount, Remaining(), cancellationToken));
            }
            catch (LocationException) when (results.Any(x => UkrainianSearchText.MatchRank(x.Location.Name, query) < 4))
            {
                complete = false;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        // Релевантність назви та пріоритет цілого населеного пункту визначають порядок підказок.
        IReadOnlyList<LocationCandidate> ranked = results
            .OrderBy(x => UkrainianSearchText.MatchRank(x.Location.Name, query))
            .ThenBy(x => x.District)
            .Select(x => x.Location)
            .DistinctBy(x => x.ExternalId)
            .Take(limit)
            .ToArray();
        if (complete)
            cache.Set(key, ranked);
        return ranked;
    }

    private async Task<List<SearchCandidate>> Candidates(
        string query,
        int count,
        TimeSpan budget,
        CancellationToken token
    )
    {
        using var body = await DownloadAsync(
            $"search?name={Uri.EscapeDataString(query)}&count={count}&language=uk&format=json",
            token,
            budget
        );
        if (
            body is null
            || body.RootElement.ValueKind != JsonValueKind.Object
            || body.RootElement.TryGetProperty("error", out _)
        )
            throw new LocationException(LocationError.InvalidProviderResponse);
        var result = new List<SearchCandidate>();
        if (!body.RootElement.TryGetProperty("results", out var array))
            return result;
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > 100)
            throw new LocationException(LocationError.InvalidProviderResponse);
        foreach (var row in array.EnumerateArray())
            if (Map(row, null) is { } location)
                result.Add(
                    new(
                        location,
                        row.TryGetProperty("feature_code", out var feature)
                            && feature.ValueKind == JsonValueKind.String
                            && feature.GetString() == "PPLX"
                    )
                );
        return result;
    }

    private sealed record SearchCandidate(LocationCandidate Location, bool District);

    // Повторне читання за зовнішнім ідентифікатором підтверджує дані вибраної підказки.
    public async Task<LocationCandidate?> GetAsync(string externalId, CancellationToken cancellationToken)
    {
        using var body = await DownloadAsync(
            $"get?id={Uri.EscapeDataString(externalId)}&language=uk&format=json",
            cancellationToken
        );
        if (body is null)
            return null;
        return Map(body.RootElement, externalId);
    }

    // HTTP-відповідь перевіряється в межах строку, дозволеного розміру та формату JSON.
    private async Task<JsonDocument?> DownloadAsync(
        string path,
        CancellationToken cancellationToken,
        TimeSpan? budget = null
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var remaining = budget ?? TimeSpan.FromSeconds(options.Value.TimeoutSeconds);
        if (remaining <= TimeSpan.Zero)
            throw new LocationException(LocationError.GeocodingTimeout);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(remaining);
        var started = Stopwatch.GetTimestamp();
        var outcome = "success";
        try
        {
            using var response = await http.GetAsync(
                new Uri(Endpoint, path),
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token
            );
            if (response.StatusCode == HttpStatusCode.NotFound && path.StartsWith("get?", StringComparison.Ordinal))
                return null;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new LocationException(LocationError.ProviderRateLimited);
            var lookupBadRequest =
                response.StatusCode == HttpStatusCode.BadRequest && path.StartsWith("get?", StringComparison.Ordinal);
            if (!response.IsSuccessStatusCode && !lookupBadRequest)
                throw new LocationException(LocationError.GeocodingUnavailable);
            if (response.Content.Headers.ContentLength > options.Value.MaxResponseBytes)
                throw new LocationException(LocationError.InvalidProviderResponse);

            // Обсяг відповіді обмежується до розбору JSON незалежно від Content-Length.
            await response.Content.LoadIntoBufferAsync(options.Value.MaxResponseBytes, timeout.Token);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            if (!lookupBadRequest)
                return document;

            var notFound =
                document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.True
                && document.RootElement.TryGetProperty("reason", out var reason)
                && reason.ValueKind == JsonValueKind.String
                && reason.GetString() == "Location ID not found.";
            document.Dispose();
            if (notFound)
                return null;
            throw new LocationException(LocationError.InvalidProviderResponse);
        }
        // Скасування клієнтом відрізняється від вичерпання часу геокодування.
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "client_canceled";
            throw;
        }
        catch (OperationCanceledException)
        {
            outcome = "timeout";
            throw new LocationException(LocationError.GeocodingTimeout);
        }
        catch (HttpRequestException exception)
        {
            outcome =
                exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded
                    ? "invalid_response"
                    : "network";
            throw new LocationException(
                exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded
                    ? LocationError.InvalidProviderResponse
                    : LocationError.GeocodingUnavailable
            );
        }
        catch (JsonException)
        {
            outcome = "invalid_json";
            throw new LocationException(LocationError.InvalidProviderResponse);
        }
        catch (IOException)
        {
            outcome = "network";
            throw new LocationException(LocationError.GeocodingUnavailable);
        }
        catch (LocationException exception)
        {
            outcome = exception.Error.ToString();
            throw;
        }
        finally
        {
            var level = outcome == "client_canceled" ? LogLevel.Debug : LogLevel.Information;
            if (logger.IsEnabled(level))
                logger.Log(
                    level,
                    "Geocoding {Provider} HTTP completed: {Outcome}, {DurationMs}ms; TraceId {TraceId}",
                    LocationService.Provider,
                    outcome,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Activity.Current?.Id
                );
        }
    }

    private static LocationCandidate? Map(JsonElement element, string? expectedId)
    {
        try
        {
            var value = element.Deserialize<GeocodingLocation>(JsonOptions);
            if (
                value is null
                || value.Id is null or <= 0 or > int.MaxValue
                || string.IsNullOrWhiteSpace(value.Name)
                || value.Name.Length > 200
                || value.Latitude is null
                || value.Longitude is null
                || value.Admin1?.Length > 200
                || value.Country?.Length > 200
                || string.IsNullOrWhiteSpace(value.FeatureCode)
                || value.CountryCode is not null
                    && (value.CountryCode.Length != 2 || !value.CountryCode.All(char.IsAsciiLetter))
            )
                throw new LocationException(LocationError.InvalidProviderResponse);
            var id = value.Id.Value.ToString(CultureInfo.InvariantCulture);
            if (expectedId is not null && id != expectedId)
                throw new LocationException(LocationError.InvalidProviderResponse);
            Coordinates coordinates;
            try
            {
                coordinates = new(value.Latitude.Value, value.Longitude.Value);
            }
            catch (LocationException)
            {
                throw new LocationException(LocationError.InvalidProviderResponse);
            }

            // До підказок входять населені пункти, а не довільні географічні об’єкти.
            if (!value.FeatureCode.StartsWith("PPL", StringComparison.Ordinal))
                return null;
            return new(
                LocationService.Provider,
                id,
                value.Name,
                value.Admin1,
                value.Country,
                value.CountryCode?.ToUpperInvariant(),
                coordinates,
                IanaTimeZone.Validate(value.Timezone)
            );
        }
        catch (JsonException)
        {
            throw new LocationException(LocationError.InvalidProviderResponse);
        }
    }

    private sealed record GeocodingLocation(
        long? Id,
        string? Name,
        decimal? Latitude,
        decimal? Longitude,
        string? Admin1,
        string? Country,
        [property: JsonPropertyName("country_code")] string? CountryCode,
        string? Timezone,
        [property: JsonPropertyName("feature_code")] string? FeatureCode
    );
}
