using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeteoAgregat.Web.Controllers;

namespace MeteoAgregat.IntegrationTests;

public sealed class LocationContractTests
{
    [Fact]
    public async Task CountryAndAdministrativeAreaCannotBeConfirmedAsCity()
    {
        var region = GeocodingTestHandler.City.Replace("PPLC", "ADM1");
        using var handler = new GeocodingTestHandler(
            (request, _) =>
                Task.FromResult(
                    GeocodingTestHandler.Json(
                        request.RequestUri!.AbsolutePath.EndsWith("search", StringComparison.Ordinal)
                            ? $"{{\"results\":[{region}]}}"
                            : region
                    )
                )
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        Assert.Empty((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Region"))!);
        await LocationsHttpTests.AddCsrf(client);
        using var response = await client.PostAsJsonAsync(
            "/api/locations/resolve",
            new
            {
                provider = "open-meteo",
                externalId = "703448"
            }
        );
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task LookupMustReturnRequestedIdAndCannotBeSatisfiedFromSuggestionCache()
    {
        using var handler = new GeocodingTestHandler(
            (request, _) =>
                Task.FromResult(
                    GeocodingTestHandler.Json(
                        request.RequestUri!.AbsolutePath.EndsWith("search", StringComparison.Ordinal)
                            ? $"{{\"results\":[{GeocodingTestHandler.City}]}}"
                            : GeocodingTestHandler.City.Replace("703448", "704213").Replace("PPLC", "ADM1")
                    )
                )
        );
        await using var factory = new ApplicationFactory(configure: handler.Configure);
        using var client = factory.CreateHttpsClient();
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
        await LocationsHttpTests.AddCsrf(client);
        using var response = await client.PostAsJsonAsync(
            "/api/locations/resolve",
            new
            {
                provider = "open-meteo",
                externalId = "703448"
            }
        );
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(
            "geocoding_invalid_response",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
        );
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task InvalidAntiforgeryTokenAndTokenFromDifferentClientAreRejected()
    {
        await using var factory = new ApplicationFactory();
        using var first = factory.CreateHttpsClient();
        await LocationsHttpTests.AddCsrf(first);
        using var second = factory.CreateHttpsClient();
        second.DefaultRequestHeaders.Add("X-CSRF-TOKEN", first.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN"));
        using var response = await second.PostAsJsonAsync("/api/locations/resolve", new
        {
            lat = 50,
            lon = 30
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "csrf_invalid",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
        );
        first.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        first.DefaultRequestHeaders.Add("X-CSRF-TOKEN", "tampered");
        using var tampered = await first.PostAsJsonAsync("/api/locations/resolve", new
        {
            lat = 50,
            lon = 30
        });
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
    }
}
