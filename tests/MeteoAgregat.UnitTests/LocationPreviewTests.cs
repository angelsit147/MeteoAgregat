using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.UnitTests;

public sealed class LocationPreviewTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, null)]
    [InlineData(91, 0)]
    [InlineData(0, -181)]
    public async Task InvalidCoordinatesNeverReachProvider(int? lat, int? lon)
    {
        var fake = new Provider();
        await Assert.ThrowsAsync<LocationException>(() =>
            new LocationPreviewService(fake).PreviewAsync(new(lat, lon), default)
        );
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task CallerCancellationPrecedesProviderAndValidation()
    {
        var fake = new Provider();
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new LocationPreviewService(fake).PreviewAsync(new(0, 0), source.Token)
        );
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task PreviewIsOnlyLabelWithoutSqlIdentityOrSubstitutedCoordinates()
    {
        var fake = new Provider();
        var result = await new LocationPreviewService(fake).PreviewAsync(new(0, 0), default);
        Assert.Equal(new LocationPreview("Label", null, "UA"), result);
        Assert.Equal(1, fake.Calls);
    }

    private sealed class Provider : IReverseGeocodingProvider
    {
        public int Calls;

        public Task<LocationPreview?> LookupAsync(Coordinates coordinates, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<LocationPreview?>(new("Label", null, "UA"));
        }
    }
}
