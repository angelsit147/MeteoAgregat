using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.IntegrationTests.Browser;

internal sealed class BrowserReverseGeocoder : IReverseGeocodingProvider
{
    public Task<LocationPreview?> LookupAsync(Coordinates coordinates, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<LocationPreview?>(new("Станишівка", "Житомирська область", "UA"));
    }
}
