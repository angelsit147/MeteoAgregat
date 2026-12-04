using MeteoAgregat.Core.Locations;
using MeteoAgregat.Infrastructure.Geocoding;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.UnitTests;

public sealed class LocationTests
{
    [Theory]
    [InlineData("50.45469", "30.52389", "50.4546,30.5238")]
    [InlineData("-50.45469", "-30.52389", "-50.4546,-30.5238")]
    [InlineData("-0.00001", "0.00001", "0.0000,0.0000")]
    [InlineData("90", "180", "90.0000,-180.0000")]
    [InlineData("-90", "-180", "-90.0000,-180.0000")]
    public void CoordinatesAreTruncatedAndCultureIndependent(string lat, string lon, string expected)
    {
        var point = new Coordinates(
            decimal.Parse(lat, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(lon, System.Globalization.CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected, point.Key);
    }

    [Theory]
    [InlineData("90.00001", "0")]
    [InlineData("-90.00001", "0")]
    [InlineData("0", "180.00001")]
    [InlineData("0", "-180.00001")]
    public void OutOfRangeCoordinatesAreRejectedBeforeTruncation(string lat, string lon)
    {
        var exception = Assert.Throws<LocationException>(() =>
            new Coordinates(
                decimal.Parse(lat, System.Globalization.CultureInfo.InvariantCulture),
                decimal.Parse(lon, System.Globalization.CultureInfo.InvariantCulture)
            )
        );
        Assert.Equal(LocationError.InvalidRequest, exception.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("К")]
    public async Task ShortQueriesNeverCallProvider(string? query)
    {
        var ports = new Ports();
        Assert.Empty(await new LocationService(ports, ports).SearchAsync(query, 10, default));
        Assert.Equal(0, ports.SearchCount);
    }

    [Fact]
    public async Task SearchNormalizesUnicodeTrimsAndAcceptsExactLengthBounds()
    {
        var ports = new Ports();
        var service = new LocationService(ports, ports);
        await service.SearchAsync("  І\u0308ж  ", 1, default);
        Assert.Equal("Їж", ports.LastQuery);
        await service.SearchAsync(" " + new string('a', 100) + " ", 10, default);
        Assert.Equal(100, ports.LastQuery!.Length);
        Assert.Equal(0, ports.SaveCount);
    }

    [Theory]
    [InlineData(0, "Kyiv")]
    [InlineData(11, "Kyiv")]
    [InlineData(10, "Ky\niv")]
    public async Task InvalidSearchFailsBeforeProvider(int limit, string query)
    {
        var ports = new Ports();
        await Assert.ThrowsAsync<LocationException>(() =>
            new LocationService(ports, ports).SearchAsync(query, limit, default)
        );
        Assert.Equal(0, ports.SearchCount);
    }

    [Fact]
    public async Task TooLongAndInvalidUnicodeQueriesAreRejected()
    {
        var ports = new Ports();
        var service = new LocationService(ports, ports);
        foreach (var query in new[] { new string('a', 101), "\ud800abc" })
            Assert.Equal(
                LocationError.InvalidRequest,
                (await Assert.ThrowsAsync<LocationException>(() => service.SearchAsync(query, 10, default))).Error
            );
    }

    [Fact]
    public async Task ResolveValidatesExclusiveReferenceOrCoordinatesAndNumericId()
    {
        var ports = new Ports();
        var service = new LocationService(ports, ports);
        ResolveLocationRequest[] invalid =
        [
            new(null, null, null, null),
            new(null, null, 1, null),
            new(null, null, null, 1),
            new("open-meteo", null, null, null),
            new(null, "1", null, null),
            new("other", "1", null, null),
            new("open-meteo", "1", 1, 1),
            new("open-meteo", "1/../../x", null, null),
            new("open-meteo", "-1", null, null),
            new("open-meteo", "0", null, null),
            new("open-meteo", "2147483648", null, null),
            new(null, null, 91, 0),
        ];
        foreach (var input in invalid)
            Assert.Equal(
                LocationError.InvalidRequest,
                (await Assert.ThrowsAsync<LocationException>(() => service.ResolveAsync(input, default))).Error
            );
        Assert.Equal(0, ports.GetCount);
        Assert.Equal(0, ports.SaveCount);
    }

    [Fact]
    public async Task CoordinatesDoNotInvokeReverseGeocoderOrInventMetadata()
    {
        var ports = new Ports();
        var result = await new LocationService(ports, ports).ResolveAsync(new(null, null, 90, 180), default);
        Assert.Equal("90.0000,-180.0000", result.Location.Coordinates.Key);
        Assert.Null(result.Location.Name);
        Assert.Null(result.Location.TimeZoneId);
        Assert.Equal(0, ports.GetCount);
        Assert.Equal(1, ports.SaveCount);
    }

    [Fact]
    public async Task UnknownReferenceIsNotSavedAndCancellationIsPreserved()
    {
        var ports = new Ports();
        var service = new LocationService(ports, ports);
        Assert.Equal(
            LocationError.NotFound,
            (
                await Assert.ThrowsAsync<LocationException>(() =>
                    service.ResolveAsync(new("open-meteo", "000123", null, null), default)
                )
            ).Error
        );
        Assert.Equal("123", ports.LastId);
        Assert.Equal(0, ports.SaveCount);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.SearchAsync("Kyiv", 10, cancellation.Token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ResolveAsync(new(null, null, 1, 1), cancellation.Token)
        );
    }

    [Fact]
    public void SuggestionCacheIsBoundedAndReadsDoNotExtendAbsoluteExpiry()
    {
        var clock = new Clock();
        var cache = new GeocodingCache(
            clock,
            Options.Create(new GeocodingOptions { CacheCapacity = 2, CacheSeconds = 10 })
        );
        cache.Set("a", []);
        cache.Set("b", []);
        cache.Set("c", []);
        Assert.False(cache.TryGet("a", out _));
        clock.UtcNow = clock.UtcNow.AddSeconds(9);
        Assert.True(cache.TryGet("b", out _));
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        Assert.False(cache.TryGet("b", out _));
        Assert.False(cache.TryGet("c", out _));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class Ports : IGeocodingProvider, ILocationStore
    {
        public int SearchCount,
            GetCount,
            SaveCount;
        public string? LastQuery,
            LastId;

        public Task<IReadOnlyList<LocationCandidate>> SearchAsync(
            string query,
            int limit,
            CancellationToken cancellationToken
        )
        {
            SearchCount++;
            LastQuery = query;
            return Task.FromResult<IReadOnlyList<LocationCandidate>>([]);
        }

        public Task<LocationCandidate?> GetAsync(string externalId, CancellationToken cancellationToken)
        {
            GetCount++;
            LastId = externalId;
            return Task.FromResult<LocationCandidate?>(null);
        }

        public Task<LocationRef> GetOrAddAsync(LocationCandidate location, CancellationToken cancellationToken)
        {
            SaveCount++;
            return Task.FromResult(new LocationRef(Guid.NewGuid(), location));
        }
    }
}
