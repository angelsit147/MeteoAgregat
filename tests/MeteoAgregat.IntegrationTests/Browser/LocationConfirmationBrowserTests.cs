using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class LocationConfirmationBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private const string Geo = """
        navigator.geolocation.getCurrentPosition=(success,error,options)=>{
          window.geoCalls=(window.geoCalls||0)+1;
          window.geoOptions=options;
          window.deliverGeo=()=>{success({coords:{latitude:50.123456,longitude:30.567891,accuracy:1200}});};
        };
        """;

    private static async Task Propose(IPage page)
    {
        await page.Locator("#geolocate").ClickAsync();
        await page.EvaluateAsync("window.deliverGeo()");
        await Expect(page.Locator("#locationConfirmation")).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task RejectionPreservesAuthenticatedProfileDefaultAndFavorites()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await GeolocationAccessBrowserTests.SignIn(page);
        var id = new Uri(page.Url).Query.Split('=')[1];
        await GeolocationAccessBrowserTests.Api(page, "/api/favorites/" + id, "PUT");
        var profile = await GeolocationAccessBrowserTests.Api(page, "/api/profile");
        await GeolocationAccessBrowserTests.Api(
            page,
            "/api/profile/settings",
            "PUT",
            new
            {
                temperatureUnit = "F",
                defaultLocationId = id,
                version = profile.GetProperty("version").GetString(),
            }
        );
        var before = (await GeolocationAccessBrowserTests.Api(page, "/api/profile")).ToString();
        var favorites = (await GeolocationAccessBrowserTests.Api(page, "/api/favorites")).ToString();
        await Propose(page);
        await page.Locator("#rejectLocation").ClickAsync();
        Assert.Equal(before, (await GeolocationAccessBrowserTests.Api(page, "/api/profile")).ToString());
        Assert.Equal(favorites, (await GeolocationAccessBrowserTests.Api(page, "/api/favorites")).ToString());
    }

    [BrowserFact]
    public async Task RepeatedClickAndCanceledNativeCallbackCannotStartPreview()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.EvaluateAsync(
            "() => {const button=document.getElementById('geolocate');button.click();button.click();}"
        );
        Assert.Equal(1, await page.EvaluateAsync<int>("window.geoCalls"));
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Скасувати визначення"
        }).ClickAsync();
        await page.EvaluateAsync("window.deliverGeo()");
        await Expect(page.Locator("#locationConfirmation")).ToHaveCountAsync(0);
        Assert.Equal(0, fixture.ProviderCalls);
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
    }

    [BrowserFact]
    public async Task LongPlaceLabelAtZoomRemainsWithinViewport()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(768);
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/locations/preview", route =>
            route.FulfillAsync(
                new()
                {
                    ContentType = "application/json",
                    Body = JsonSerializer.Serialize(
                        new
                        {
                            name = new string('A', 200),
                            adminRegion = new string('B', 200),
                            countryCode = "UA",
                        }
                    ),
                }
            )
        );
        await page.GotoAsync("/");
        await page.EvaluateAsync("document.documentElement.style.zoom='2'");
        await Propose(page);
        var box = (await page.Locator("#locationConfirmation").BoundingBoxAsync())!;
        Assert.True(box.X >= 0 && box.X + box.Width <= 768);
        await page.Locator("#rejectLocation").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
    }

    [BrowserTheory]
    [InlineData("button")]
    [InlineData("escape")]
    [InlineData("close")]
    public async Task RejectionNeverResolvesPersistsOrChangesWeatherHistoryAndUrl(string action)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var url = page.Url;
        var history = await page.EvaluateAsync<string>("localStorage.getItem('meteo.history.v1')");
        await using var db = fixture.Sql.CreateContext();
        var count = await db.Locations.CountAsync();
        var resolves = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/locations/resolve", StringComparison.Ordinal))
                resolves++;
        };
        await Propose(page);
        await Expect(page.Locator("#recognizedPlace")).ToContainTextAsync("Станишівка, Житомирська область, Україна");
        Assert.Equal(count, await db.Locations.CountAsync());
        Assert.Equal(0, resolves);
        if (action == "escape")
            await page.Keyboard.PressAsync("Escape");
        else if (action == "close")
            await page.GetByRole(AriaRole.Button, new()
            {
                Name = "Закрити підтвердження"
            }).ClickAsync();
        else
            await page.Locator("#rejectLocation").ClickAsync();
        await Expect(page.Locator("#locationConfirmation")).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        Assert.Equal(url, page.Url);
        Assert.Equal(history, await page.EvaluateAsync<string>("localStorage.getItem('meteo.history.v1')"));
        Assert.Equal(count, await db.Locations.CountAsync());
        Assert.Equal(0, resolves);
    }

    [BrowserFact]
    public async Task NavigationDuringReverseDoesNotResolveOrSaveCoordinates()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(
            Geo
                + """
                const actualFetch=window.fetch;
                window.fetch=(url,options)=>String(url)==='/api/locations/preview'
                  ? new Promise(()=>{}) : actualFetch(url,options);
                """
        );
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var resolves = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/locations/resolve", StringComparison.Ordinal))
                resolves++;
        };
        await page.Locator("#geolocate").ClickAsync();
        await page.EvaluateAsync("window.deliverGeo()");
        await page.GotoAsync("/privacy.html");
        await Expect(page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Політика приватності",
            Exact = true
        }))
            .ToBeVisibleAsync();
        Assert.Equal(0, resolves);
        Assert.Equal(0, fixture.ProviderCalls);
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('meteo.history.v1')"));
    }

    [BrowserFact]
    public async Task DoubleConfirmationCommitsOriginalCoordinatesExactlyOnce()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var resolves = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/locations/resolve", StringComparison.Ordinal))
                resolves++;
        };
        await Propose(page);
        Assert.Equal(0, fixture.ProviderCalls);
        var pending = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.EvaluateAsync(
            "() => {const button=document.getElementById('confirmLocation');button.click();button.click();}"
        );
        using var result = JsonDocument.Parse(await (await pending).TextAsync());
        var place = result.RootElement.GetProperty("location");
        Assert.Equal(50.1234m, place.GetProperty("latitude").GetDecimal());
        Assert.Equal(30.5678m, place.GetProperty("longitude").GetDecimal());
        Assert.Equal(1, resolves);
        Assert.Equal(4, fixture.ProviderCalls);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync("±1200 м");
    }

    [BrowserTheory]
    [InlineData(503, "geocoding_not_configured")]
    [InlineData(504, "geocoding_timeout")]
    [InlineData(502, "geocoding_credentials_rejected")]
    [InlineData(429, "geocoding_rate_limited")]
    public async Task ReverseFailureStillRequiresExplicitCoordinateAcceptance(int status, string code)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/locations/preview", route =>
            route.FulfillAsync(
                new()
                {
                    Status = status,
                    ContentType = "application/problem+json",
                    Body = JsonSerializer.Serialize(new
                    {
                        title = "Визначення назви тимчасово недоступне.",
                        code
                    }),
                }
            )
        );
        await page.GotoAsync("/");
        await Propose(page);
        await Expect(page.Locator("#locationConfirmation")).ToContainTextAsync("Не вдалося визначити назву");
        Assert.Equal(0, fixture.ProviderCalls);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Використати ці координати"
        }).ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
    }

    [BrowserFact]
    public async Task EmptyReverseResultsDoNotInventPlace()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/locations/preview", route =>
            route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = "null"
            })
        );
        await page.GotoAsync("/");
        await Propose(page);
        await Expect(page.Locator("#recognizedPlace")).ToHaveCountAsync(0);
        await page.Locator("#rejectLocation").ClickAsync();
        Assert.Equal(0, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task LateReverseResponseCannotReopenAfterCancelAndManualSelection()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(
            Geo
                + """
                const originalFetch=window.fetch;
                window.fetch=(url,options)=>String(url)==='/api/locations/preview'
                  ? new Promise(resolve=>window.finishPreview=()=>resolve(new Response('{"name":"Old place","countryCode":"UA"}',{headers:{'Content-Type':'application/json'}})))
                  : originalFetch(url,options);
                """
        );
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.Locator("#geolocate").ClickAsync();
        await page.EvaluateAsync("window.deliverGeo()");
        await page.WaitForFunctionAsync("typeof window.finishPreview === 'function'");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Скасувати визначення"
        }).ClickAsync();
        await GuestBrowserTests.SearchKyiv(page);
        var url = page.Url;
        await page.EvaluateAsync(
            "async()=>{window.finishPreview();await new Promise(resolve=>setTimeout(resolve,0));}"
        );
        await Expect(page.Locator("#locationConfirmation")).ToHaveCountAsync(0);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        Assert.Equal(url, page.Url);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(360, false)]
    [InlineData(1920, true)]
    public async Task DialogIsCenteredModalKeyboardAccessibleAndResponsive(int width, bool dark)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        await context.AddInitScriptAsync(Geo);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new()
        {
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await page.GotoAsync("/");
        await Propose(page);
        var dialog = page.GetByRole(AriaRole.Dialog, new()
        {
            Name = "Підтвердження місцеперебування"
        });
        await Expect(dialog).ToHaveAttributeAsync("aria-modal", "true");
        await Expect(dialog).ToContainTextAsync("Координати від браузера: 50.1235, 30.5679.");
        await Expect(dialog).Not.ToContainTextAsync("Оцінка браузера");
        await Expect(dialog).Not.ToContainTextAsync("найближче розпізнане");
        await Expect(dialog).Not.ToContainTextAsync("OpenWeather");
        await Expect(dialog).Not.ToContainTextAsync("Прогноз буде");
        await Expect(dialog.Locator("a, img")).ToHaveCountAsync(0);
        await Expect(page.Locator("#weatherApp")).Not.ToContainTextAsync("За дією «Моя локація»");
        await Expect(page.Locator("footer").GetByRole(AriaRole.Link, new()
        {
            Name = "OpenWeather",
            Exact = true
        }))
            .ToHaveAttributeAsync("href", "https://openweathermap.org/");
        await Expect(page.Locator("#rejectLocation")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(page.Locator("#confirmLocation")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(dialog.GetByRole(AriaRole.Button, new()
        {
            Name = "Закрити підтвердження"
        })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(page.Locator("#confirmLocation")).ToBeFocusedAsync();
        var box = (await dialog.BoundingBoxAsync())!;
        Assert.InRange(Math.Abs(box.X + box.Width / 2 - width / 2.0), 0, 2);
        Assert.InRange(Math.Abs(box.Y + box.Height / 2 - page.ViewportSize!.Height / 2.0), 0, 2);
        Assert.True(box.Width <= width - 30);
        Assert.True(box.Height <= (width == 360 ? 520 : 430));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"compact-confirmation-{width}-{dark}.png"),
                FullPage = true
            }
        );
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
    }
}
