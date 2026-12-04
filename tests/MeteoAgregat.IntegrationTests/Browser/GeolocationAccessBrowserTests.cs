using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class GeolocationAccessBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private const string Geo = """
        navigator.geolocation.getCurrentPosition=(success,error)=>{
          window.deliverGeo=coords=>success({coords});
          window.rejectGeo=code=>error({code});
        };
        """;

    internal static Task<JsonElement> Api(IPage page, string path, string method = "GET", object? body = null) =>
        page.EvaluateAsync<JsonElement>(
            """
            async ({path,method,body})=>{
              const {request}=await import('/assets/react/client.js');
              return await request(path,{method,...(body?{body}:{}),access:'optional'});
            }
            """,
            new
            {
                path,
                method,
                body,
            }
        );

    internal static async Task SignIn(IPage page)
    {
        var email = Guid.NewGuid().ToString("N") + "@example.invalid";
        var bootstrap = await Api(page, "/api/auth/csrf");
        await Api(
            page,
            "/api/auth/register",
            "POST",
            new
            {
                displayName = "Geo fixture",
                email,
                password = "Geo!Fixture42",
                confirmPassword = "Geo!Fixture42",
                acceptedTerms = true,
                termsVersion = bootstrap.GetProperty("termsVersion").GetString(),
            }
        );
        await Api(page, "/api/auth/login", "POST", new
        {
            email,
            password = "Geo!Fixture42"
        });
        await page.EvaluateAsync(
            "async()=>{const s=await import('/assets/react/client.js');s.completeIdentityChange();await s.loadAccount();}"
        );
    }

    private static async Task Deliver(IPage page, double lat = 34.070872, double lon = -117.592848, int accuracy = 47)
    {
        await page.Locator("#geolocate").ClickAsync();
        var response = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.EvaluateAsync(
            "coords=>window.deliverGeo(coords)",
            new
            {
                latitude = lat,
                longitude = lon,
                accuracy,
            }
        );
        await page.Locator("#confirmLocation").ClickAsync();
        using var json = JsonDocument.Parse(await (await response).TextAsync());
        var location = json.RootElement.GetProperty("location");
        Assert.InRange(Math.Abs(location.GetProperty("latitude").GetDouble() - lat), 0, .0001);
        Assert.InRange(Math.Abs(location.GetProperty("longitude").GetDouble() - lon), 0, .0001);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync($"±{accuracy} м");
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedDeviceLookupIgnoresHistoryDefaultAndFavorites(bool authenticated)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        if (authenticated)
        {
            await SignIn(page);
            var profile = await Api(page, "/api/profile");
            var city = new Uri(page.Url).Query.Split('=')[1];
            await Api(page, "/api/favorites/" + city, "PUT");
            await Api(
                page,
                "/api/profile/settings",
                "PUT",
                new
                {
                    temperatureUnit = "C",
                    defaultLocationId = city,
                    version = profile.GetProperty("version").GetString(),
                }
            );
        }

        await Deliver(page);
        await Expect(page.Locator("#geoOrigin")).ToContainTextAsync("може помилятися");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync("від браузера");
        await GuestBrowserTests.SearchKyiv(page);
        await Deliver(page, 49.125678, 29.123456, 20);
        await Expect(page.GetByRole(AriaRole.Combobox)).ToHaveValueAsync("");
        var history = await page.EvaluateAsync<JsonElement>("JSON.parse(localStorage.getItem('meteo.history.v1'))");
        Assert.Equal(3, history.GetArrayLength());
        Assert.DoesNotContain("accuracy", history.ToString(), StringComparison.Ordinal);
        if (authenticated)
        {
            var profile = await Api(page, "/api/profile");
            Assert.Equal("Київ", profile.GetProperty("defaultLocation").GetProperty("name").GetString());
            Assert.Equal(1, (await Api(page, "/api/favorites")).GetArrayLength());
        }
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopeningCoordinateLocationDoesNotReuseAccuracy(bool reload)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Deliver(page);
        if (reload)
            await page.ReloadAsync();
        else
            await page.Locator("#history .location-item").First.ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#locationSubtitle")).Not.ToContainTextAsync("±47");
        await Expect(page.Locator("#geoOrigin")).ToBeHiddenAsync();
        await Deliver(page, accuracy: 28);
    }

    [BrowserFact]
    public async Task SameBrowserAccountChangeKeepsOnlyPublicHistoryFromPreviousAccount()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await SignIn(page);
        var city = new Uri(page.Url).Query.Split('=')[1];
        var profile = await Api(page, "/api/profile");
        await Api(
            page,
            "/api/profile/settings",
            "PUT",
            new
            {
                temperatureUnit = "F",
                defaultLocationId = city,
                version = profile.GetProperty("version").GetString(),
            }
        );
        await Api(page, "/api/favorites/" + city, "PUT");
        var firstId = profile.GetProperty("userId").GetGuid();
        await page.EvaluateAsync(
            "async()=>{const s=await import('/assets/react/client.js');if(!await s.logout())throw Error('logout failed');}"
        );
        await SignIn(page);
        var current = await Api(page, "/api/profile");
        Assert.NotEqual(firstId, current.GetProperty("userId").GetGuid());
        Assert.Equal(JsonValueKind.Null, current.GetProperty("defaultLocation").ValueKind);
        Assert.Equal("C", current.GetProperty("temperatureUnit").GetString());
        Assert.Empty((await Api(page, "/api/favorites")).EnumerateArray());
        var stored = await page.EvaluateAsync<string>("JSON.stringify({...localStorage})");
        Assert.Contains(city, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(firstId.ToString(), stored, StringComparison.Ordinal);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(0);
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("не вибрано");
    }

    [BrowserTheory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{latitude:null,longitude:30,accuracy:5}")]
    [InlineData("{latitude:NaN,longitude:Infinity,accuracy:5}")]
    public async Task MissingOrInvalidCoordsPreservePreviousForecast(string coords)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var before = page.Url;
        await page.Locator("#geolocate").ClickAsync();
        await page.EvaluateAsync("window.deliverGeo(" + coords + ")");
        await Expect(page.Locator("#notice")).ToContainTextAsync("коректні координати");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        Assert.Equal(before, page.Url);
        Assert.Equal(4, fixture.ProviderCalls);
    }
}
