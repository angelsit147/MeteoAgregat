using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeteoAgregat.Web.Controllers;
using Microsoft.AspNetCore.WebUtilities;

namespace MeteoAgregat.IntegrationTests;

public sealed class UkrainianGeocodingTests
{
    [Fact]
    public async Task FailedOptionalLookupPreservesOriginalPrefixResults()
    {
        var prefix = GeocodingTestHandler.City.Replace("Київ", "Станишівка-Нова");
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                var name = QueryHelpers.ParseQuery(request.RequestUri!.Query)["name"];
                return Task.FromResult(
                    name == "Станишівка"
                        ? GeocodingTestHandler.Json($"{{\"results\":[{prefix}]}}")
                        : GeocodingTestHandler.Json("{}", HttpStatusCode.ServiceUnavailable)
                );
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var rows = await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Станишівка");
        Assert.Equal("Станишівка-Нова", Assert.Single(rows!).Name);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task NativePrefixDoesNotHideExactTransliteration()
    {
        var prefix = GeocodingTestHandler.City.Replace("Київ", "Станишівка-Нова");
        var exact = GeocodingTestHandler.City.Replace("Київ", "Stanyshivka").Replace("703448", "692945");
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                var name = QueryHelpers.ParseQuery(request.RequestUri!.Query)["name"];
                return Task.FromResult(
                    GeocodingTestHandler.Json($"{{\"results\":[{(name == "Станишівка" ? prefix : exact)}]}}")
                );
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var rows = await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Станишівка");
        Assert.Equal(new[] { "692945", "703448" }, rows!.Select(r => r.ExternalId));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("Київ", "Kyiv")]
    [InlineData("Житомир", "Zhytomyr")]
    [InlineData("Станишівка", "Stanyshivka")]
    [InlineData("Хоростків", "Khorostkiv")]
    [InlineData("Львів", "Lviv")]
    [InlineData("Одеса", "Odesa")]
    public async Task MissingOriginalUsesOneRealIdentityAlternativeAndCachesFinalResult(
        string original,
        string alternative
    )
    {
        var observed = new List<string>();
        using var handler = new GeocodingTestHandler(
            (request, _) =>
            {
                var query = QueryHelpers.ParseQuery(request.RequestUri!.Query)["name"].ToString();
                observed.Add(query);
                return Task.FromResult(
                    GeocodingTestHandler.Json(
                        query == original
                            ? "{}"
                            : $"{{\"results\":[{GeocodingTestHandler.City.Replace("Київ", alternative)}]}}"
                    )
                );
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var path = "/api/locations/search?q=" + Uri.EscapeDataString(original);
        var result = Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>(path))!);
        Assert.Equal("703448", result.ExternalId);
        Assert.Equal(50.4546m, result.Latitude);
        Assert.Equal(alternative, result.Name);
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>(path))!);
        Assert.Equal(new[] { original, alternative }, observed);
    }

    [Theory]
    [InlineData("Коростків", "Korostkiv")]
    [InlineData("Станишівки", "Stanyshivky")]
    public async Task MissingAlternativeDoesNotGuessOtherTownOrInflectedName(string original, string alternative)
    {
        var observed = new List<string>();
        using var handler = new GeocodingTestHandler(
            (r, _) =>
            {
                observed.Add(QueryHelpers.ParseQuery(r.RequestUri!.Query)["name"].ToString());
                return Task.FromResult(GeocodingTestHandler.Json("{}"));
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        Assert.Empty(
            (
                await client.GetFromJsonAsync<LocationResponse[]>(
                    "/api/locations/search?q=" + Uri.EscapeDataString(original)
                )
            )!
        );
        Assert.Equal(new[] { original, alternative }, observed);
    }

    [Fact]
    public async Task ExistingRelevantUkrainianAndInternationalResultsDoNotDoubleTraffic()
    {
        using var handler = new GeocodingTestHandler(
            (r, _) =>
            {
                var q = QueryHelpers.ParseQuery(r.RequestUri!.Query)["name"].ToString();
                return Task.FromResult(
                    GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City.Replace("Київ", q)}]}}")
                );
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        foreach (var query in new[] { "Киї", "Київ", "Kyiv", "London", "Berlin" })
            Assert.Single(
                (
                    await client.GetFromJsonAsync<LocationResponse[]>(
                        "/api/locations/search?q=" + Uri.EscapeDataString(query)
                    )
                )!
            );
        Assert.Equal(5, handler.Calls);
    }

    [Fact]
    public async Task OriginalAndAlternativeMergeByProviderIdAndExactMatchesWin()
    {
        var other = GeocodingTestHandler.City.Replace("703448", "8").Replace("Київ", "Other");
        var exact = GeocodingTestHandler.City.Replace("703448", "692945").Replace("Київ", "Stanyshivka");
        var namesake = exact.Replace("692945", "692947").Replace("Місто Київ", "Інша область");
        using var handler = new GeocodingTestHandler(
            (r, _) =>
                Task.FromResult(
                    GeocodingTestHandler.Json(
                        QueryHelpers.ParseQuery(r.RequestUri!.Query)["name"] == "Станишівка"
                            ? $"{{\"results\":[{other}]}}"
                            : $"{{\"results\":[{exact},{other},{namesake}]}}"
                    )
                )
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        var result = (await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Станишівка"))!;
        Assert.Equal(new[] { "692945", "692947", "8" }, result.Select(x => x.ExternalId));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData(429, 503, "geocoding_rate_limited")]
    [InlineData(503, 503, "geocoding_unavailable")]
    [InlineData(200, 502, "geocoding_invalid_response")]
    public async Task FailureOfOriginalDoesNotTriggerFallbackRetry(int status, int expected, string code)
    {
        using var handler = new GeocodingTestHandler(
            (_, _) =>
                Task.FromResult(GeocodingTestHandler.Json(status == 200 ? "bad json" : "{}", (HttpStatusCode)status))
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        using var result = await client.GetAsync("/api/locations/search?q=Станишівка");
        Assert.Equal(expected, (int)result.StatusCode);
        Assert.Equal(code, (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task AlternativeSharesOriginalDeadlineInsteadOfGettingAnotherTimeoutBudget()
    {
        var calls = 0;
        using var handler = new GeocodingTestHandler(
            async (_, token) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    await Task.Delay(650, token);
                    return GeocodingTestHandler.Json("{}");
                }

                await Task.Delay(650, token);
                return GeocodingTestHandler.Json("{}");
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        using var result = await client.GetAsync("/api/locations/search?q=Станишівка");
        Assert.Equal(HttpStatusCode.GatewayTimeout, result.StatusCode);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task AbortDuringAlternativeDoesNotPoisonNextSearch()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new GeocodingTestHandler(
            async (r, ct) =>
            {
                var q = QueryHelpers.ParseQuery(r.RequestUri!.Query)["name"].ToString();
                if (q == "Станишівка")
                    return GeocodingTestHandler.Json("{}");
                if (q == "Stanyshivka")
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }

                return GeocodingTestHandler.Json($"{{\"results\":[{GeocodingTestHandler.City}]}}");
            }
        );
        await using var app = new ApplicationFactory(configure: handler.Configure);
        using var client = app.CreateHttpsClient();
        using var cancel = new CancellationTokenSource();
        var pending = client.GetAsync("/api/locations/search?q=Станишівка", cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Single((await client.GetFromJsonAsync<LocationResponse[]>("/api/locations/search?q=Kyiv"))!);
    }
}
