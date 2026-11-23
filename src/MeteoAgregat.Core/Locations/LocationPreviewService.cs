namespace MeteoAgregat.Core.Locations;

public sealed record PreviewLocationRequest(decimal? Lat, decimal? Lon);

public sealed record LocationPreview(string Name, string? AdminRegion, string CountryCode);

public interface IReverseGeocodingProvider
{
    Task<LocationPreview?> LookupAsync(Coordinates coordinates, CancellationToken cancellationToken);
}

public sealed class LocationPreviewService(IReverseGeocodingProvider provider)
{
    public Task<LocationPreview?> PreviewAsync(PreviewLocationRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Lat is null || request.Lon is null)
            throw new LocationException(LocationError.InvalidRequest);
        return provider.LookupAsync(new Coordinates(request.Lat.Value, request.Lon.Value), cancellationToken);
    }
}
