using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.Core.Weather.Aggregation;

public sealed record ForecastCacheKey(
    string Value,
    Coordinates Coordinates,
    string? TimeZoneId,
    DateOnly? LocalStartDate,
    string AlgorithmVersion,
    string ProviderConfigVersion
);

public sealed record StoredForecast(ForecastPacket Packet, DateTimeOffset ExpiresAtUtc);

public enum ForecastSaveResult
{
    Saved,
    Conflict,
    Unavailable,
    Invalid,
    Capacity,
}

public sealed class ForecastStoreException() : Exception("Forecast cache unavailable.");

// Контракт кешу передає пакет зі строком актуальності та явний результат збереження.
public interface IForecastStore
{
    Task<StoredForecast?> ReadAsync(ForecastCacheKey key, CancellationToken cancellationToken);
    Task<ForecastSaveResult> SaveAsync(
        ForecastCacheKey key,
        StoredForecast forecast,
        CancellationToken cancellationToken
    );
    Task<int> CleanupAsync(CancellationToken cancellationToken);
}
