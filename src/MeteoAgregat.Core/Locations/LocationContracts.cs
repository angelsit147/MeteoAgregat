namespace MeteoAgregat.Core.Locations;

public enum LocationError
{
    InvalidRequest,
    NotFound,
    GeocodingUnavailable,
    GeocodingTimeout,
    InvalidProviderResponse,
    ProviderRateLimited,
    StorageUnavailable,
    ProviderNotConfigured,
    ProviderCredentialsRejected,
}

public sealed class LocationException(LocationError error) : Exception("Location operation failed.")
{
    public LocationError Error { get; } = error;
}

public sealed record LocationCandidate(
    string? Provider,
    string? ExternalId,
    string? Name,
    string? AdminRegion,
    string? Country,
    string? CountryCode,
    Coordinates Coordinates,
    string? TimeZoneId
);

public sealed record LocationRef(Guid LocationId, LocationCandidate Location);

public sealed record ResolveLocationRequest(string? Provider, string? ExternalId, decimal? Lat, decimal? Lon);

public interface IGeocodingProvider
{
    Task<IReadOnlyList<LocationCandidate>> SearchAsync(string query, int limit, CancellationToken cancellationToken);
    Task<LocationCandidate?> GetAsync(string externalId, CancellationToken cancellationToken);
}

public interface ILocationStore
{
    Task<LocationRef> GetOrAddAsync(LocationCandidate location, CancellationToken cancellationToken);
}
