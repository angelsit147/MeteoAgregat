using System.Globalization;
using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;

// Ключ MET розрізняє канонічні координати та задану або відсутню висоту.
public readonly record struct MetCacheKey(string CoordinateKey, string AltitudeKey)
{
    public const string Provider = "met-norway";
    public const string Endpoint = "locationforecast-2.0/compact";
    public const string Schema = "met-lf2-json-v1";

    public static MetCacheKey From(WeatherRequest request) =>
        new(request.Coordinates.Key, request.AltitudeMeters?.ToString(CultureInfo.InvariantCulture) ?? "none");
}

// Стан відповіді MET зберігає тіло, актуальність і незалежні обмеження наступного запиту.
public sealed record MetCacheEntry(MetCacheKey Key)
{
    public string SchemaVersion { get; init; } = MetCacheKey.Schema;
    public string? BodyJson
    {
        get; init;
    }
    public string? LastModified
    {
        get; init;
    }
    public DateTimeOffset? HttpExpiresAtUtc
    {
        get; init;
    }
    public DateTimeOffset? FreshUntilUtc
    {
        get; init;
    }
    public DateTimeOffset? IssuedAtUtc
    {
        get; init;
    }
    public DateTimeOffset? DownloadedAtUtc
    {
        get; init;
    }
    public DateTimeOffset? ValidatedAtUtc
    {
        get; init;
    }

    public DateTimeOffset? LastRequestAtUtc
    {
        get; init;
    }
    public DateTimeOffset? ResponseDateAtUtc
    {
        get; init;
    }
    public int? ResponseAgeSeconds
    {
        get; init;
    }
    public DateTimeOffset NextAllowedAtUtc
    {
        get; init;
    }
    public DateTimeOffset LastAccessedAtUtc
    {
        get; init;
    }
    public ProviderFailure LastFailure
    {
        get; init;
    }
    public int? LastHttpStatus
    {
        get; init;
    }
    public bool RequestPending
    {
        get; init;
    }
    public bool Persisted { get; init; } = true;

    public bool HasCompatibleBody =>
        BodyJson is not null
        && SchemaVersion == MetCacheKey.Schema
        && DownloadedAtUtc.HasValue
        && ValidatedAtUtc.HasValue;

    // Повторне використання потребує сумісного тіла, завершеного запиту й чинних часових меж.
    public bool IsFresh(DateTimeOffset now) =>
        HasCompatibleBody
        && !RequestPending
        && HttpExpiresAtUtc > now
        && FreshUntilUtc > now
        && ValidatedAtUtc <= now
        && DownloadedAtUtc <= ValidatedAtUtc;
}

public sealed class MetCacheStoreException : Exception
{
    public bool CapacityExceeded
    {
        get;
    }

    public MetCacheStoreException(bool capacityExceeded = false)
        : base("MET cache storage is unavailable.") => CapacityExceeded = capacityExceeded;
}

public interface IMetResponseStore
{
    Task<MetCacheEntry?> ReadAsync(MetCacheKey key, CancellationToken cancellationToken);
    Task SaveAsync(MetCacheEntry entry, CancellationToken cancellationToken);
}
