using System.Net;
using System.Net.Http.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Web.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MeteoAgregat.IntegrationTests;

[Trait("Category", "SqlServer")]
[Collection("SqlServer")]
public sealed class LocationsSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task OnlyConfirmedLocationsAreSavedAndExternalIdentityIsIdempotent()
    {
        using var handler = new GeocodingTestHandler(
            (request, _) =>
                Task.FromResult(
                    GeocodingTestHandler.Json(
                        request.RequestUri!.AbsolutePath.EndsWith("search", StringComparison.Ordinal)
                            ? $"{{\"results\":[{GeocodingTestHandler.City}]}}"
                            : GeocodingTestHandler.City
                    )
                )
        );
        await using var factory = new ApplicationFactory(fixture.ConnectionString, configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        await using var database = fixture.CreateContext();
        var before = await database.Locations.CountAsync();
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
        Assert.Equal(before, await database.Locations.CountAsync());
        await LocationsHttpTests.AddCsrf(client);

        var input = new
        {
            provider = "open-meteo",
            externalId = "703448",
            name = "Forged",
            latitude = 0,
            longitude = 0,
        };
        using var first = await client.PostAsJsonAsync("/api/locations/resolve", input);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var saved = (await first.Content.ReadFromJsonAsync<LocationResponse>())!;
        using var second = await client.PostAsJsonAsync("/api/locations/resolve", input);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(saved.LocationId, (await second.Content.ReadFromJsonAsync<LocationResponse>())!.LocationId);
        Assert.Equal(3, handler.Calls);
        var entity = await database.Locations.SingleAsync(x => x.Id == saved.LocationId);
        Assert.Equal("Київ", entity.Name);
        Assert.Equal("Україна", entity.Country);
        Assert.Equal("UA", entity.CountryCode);
        Assert.Equal("Europe/Kyiv", entity.TimeZoneId);
        Assert.Equal("open-meteo", entity.TimeZoneSource);
        Assert.Equal(50.4546m, entity.Latitude);
        Assert.Equal("50.4546,30.5238", entity.CoordinateKey);
        Assert.Single(
            await database
                .Locations.Where(x => x.GeocodingProvider == "open-meteo" && x.ExternalId == "703448")
                .ToListAsync()
        );
    }

    [SqlServerFact]
    public async Task DirectCoordinateBoundariesAndAntimeridianUseOnePointWithoutGeocoding()
    {
        using var handler = new GeocodingTestHandler(
            (_, _) => throw new InvalidOperationException("No reverse geocoding.")
        );
        await using var factory = new ApplicationFactory(fixture.ConnectionString, configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        await LocationsHttpTests.AddCsrf(client);
        var northA = await ResolvePoint(client, 90, 180);
        var northB = await ResolvePoint(client, 90, -180);
        Assert.Equal(northA.LocationId, northB.LocationId);
        Assert.Null(northA.Name);
        Assert.Null(northA.TimeZoneId);
        Assert.Null(northA.Provider);
        var south = await ResolvePoint(client, -90, -180);
        Assert.NotEqual(northA.LocationId, south.LocationId);
        var truncatedA = await ResolvePoint(client, -12.345678m, 34.56789m);
        var truncatedB = await ResolvePoint(client, -12.345699m, 34.567899m);
        Assert.Equal(truncatedA.LocationId, truncatedB.LocationId);
        Assert.Equal(-12.3456m, truncatedA.Latitude);
        Assert.Equal(0, handler.Calls);
    }

    [SqlServerFact]
    public async Task SameNamedCitiesHaveDistinctIdentitiesAndPointsDoNotImpersonateCities()
    {
        var suffix = Guid.NewGuid().ToString("N");
        await using var database = fixture.CreateContext();
        var store = new LocationStore(database, TimeProvider.System);
        var coordinates = new Coordinates(1.2m, 3.4m);
        var first = await store.GetOrAddAsync(
            new("test-geocoder", suffix + "a", "Same name", "Region A", "Country", "UA", coordinates, null),
            default
        );
        var second = await store.GetOrAddAsync(
            new("test-geocoder", suffix + "b", "Same name", "Region B", "Country", "UA", coordinates, null),
            default
        );
        var point = await store.GetOrAddAsync(new(null, null, null, null, null, null, coordinates, null), default);
        Assert.NotEqual(first.LocationId, second.LocationId);
        Assert.NotEqual(first.LocationId, point.LocationId);
        Assert.NotEqual(second.LocationId, point.LocationId);
    }

    [SqlServerFact]
    public async Task VerifiedMetadataIsRefreshedWithoutChangingIdentityOrCreationTime()
    {
        await using var database = fixture.CreateContext();
        var store = new LocationStore(database, TimeProvider.System);
        var original = new LocationCandidate(
            "test-geocoder",
            Guid.NewGuid().ToString("N"),
            "Old",
            null,
            null,
            null,
            new(1, 2),
            null
        );
        var first = await store.GetOrAddAsync(original, default);
        var createdAt = (await database.Locations.SingleAsync(x => x.Id == first.LocationId)).CreatedAtUtc;
        var changed = await store.GetOrAddAsync(
            original with
            {
                Name = "Updated",
                Country = "Україна",
                TimeZoneId = "Europe/Kyiv",
            },
            default
        );
        Assert.Equal(first.LocationId, changed.LocationId);
        Assert.Equal("Updated", changed.Location.Name);
        Assert.Equal("Україна", changed.Location.Country);
        Assert.Equal(createdAt, (await database.Locations.SingleAsync(x => x.Id == first.LocationId)).CreatedAtUtc);
    }

    [SqlServerFact]
    public async Task ConcurrentExternalIdentityInsertsRecoverFromUniqueConstraintRace() =>
        await AssertConcurrentInsert(
            new("test-geocoder", Guid.NewGuid().ToString("N"), "Concurrent", null, null, null, new(12, 34), null)
        );

    [SqlServerFact]
    public async Task ConcurrentCoordinateInsertsRecoverFromUniqueConstraintRace() =>
        await AssertConcurrentInsert(new(null, null, null, null, null, null, new(23.4567m, 45.6789m), null));

    private async Task AssertConcurrentInsert(LocationCandidate candidate)
    {
        const int count = 4;
        var barrier = new InsertBarrier(count);

        async Task<LocationRef> Insert()
        {
            await using var database = new MeteoDbContext(
                new DbContextOptionsBuilder<MeteoDbContext>()
                    .UseSqlServer(fixture.ConnectionString, sql => sql.UseCompatibilityLevel(160))
                    .AddInterceptors(barrier)
                    .Options
            );
            return await new LocationStore(database, TimeProvider.System).GetOrAddAsync(candidate, default);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => Insert()));
        Assert.Equal(count, barrier.Arrivals);
        Assert.Single(results.Select(x => x.LocationId).Distinct());
        await using var check = fixture.CreateContext();
        var id = results[0].LocationId;
        Assert.Single(await check.Locations.Where(x => x.Id == id).ToListAsync());
    }

    private static async Task<LocationResponse> ResolvePoint(HttpClient client, decimal lat, decimal lon)
    {
        using var response = await client.PostAsJsonAsync("/api/locations/resolve", new
        {
            lat,
            lon
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LocationResponse>())!;
    }

    private sealed class InsertBarrier(int participants) : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;

        public int Arrivals => arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Increment(ref arrivals) == participants)
                released.SetResult();
            await released.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            return result;
        }
    }
}
