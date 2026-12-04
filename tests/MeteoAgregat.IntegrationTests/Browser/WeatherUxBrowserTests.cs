using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class WeatherUxBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData("Kyiv", "Київ")]
    [InlineData("Київ", "Київ")]
    [InlineData("London", "London")]
    [InlineData("Berlin", "Berlin")]
    public async Task FirstCurrentSuggestionIsSelectedAndEnterOpensIt(string query, string title)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync(query);
        await Expect(page.GetByRole(AriaRole.Option).First).ToHaveAttributeAsync("aria-selected", "true");
        Assert.False(string.IsNullOrEmpty(await input.GetAttributeAsync("aria-activedescendant")));
        await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        await input.PressAsync("Enter");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync(title);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Найближчий прогноз");
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task UpdatingSuggestionsRemainVisibleButCannotBeSelectedAndClearCancelsEverything()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("Kyiv");
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        await input.FillAsync("London");
        await Expect(page.GetByRole(AriaRole.Listbox)).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveAttributeAsync("aria-disabled", "true");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("Оновлюємо");
        await input.PressAsync("Enter");
        await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("London");
        await input.PressAsync("Enter");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("London");
        await input.FillAsync("slow");
        await page.WaitForTimeoutAsync(600);
        await input.FillAsync("Berlin");
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("Berlin");
        await page.WaitForTimeoutAsync(1250);
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("Berlin");
        foreach (var text in new[] { "Berli", "Berl", "Ber", "Be", "B", "" })
            await input.FillAsync(text);
        await Expect(page.GetByRole(AriaRole.Listbox)).ToBeHiddenAsync();
        await Expect(input).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(page.Locator(".search-status")).ToBeEmptyAsync();
        await page.WaitForTimeoutAsync(700);
        await Expect(page.GetByRole(AriaRole.Listbox)).ToBeHiddenAsync();
        Assert.Empty(errors);
    }

    [BrowserFact]
    public async Task SearchTimeoutAndNetworkErrorAreDistinctAndFollowingQuerySucceeds()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.RouteAsync("**/api/locations/search?*", r =>
            r.FulfillAsync(
                new()
                {
                    Status = 504,
                    ContentType = "application/problem+json",
                    Body = "{\"code\":\"geocoding_timeout\",\"title\":\"Сервіс геокодування не відповів вчасно.\"}",
                }
            )
        );
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("не відповів вчасно");
        await Expect(page.GetByRole(AriaRole.Combobox)).ToHaveAttributeAsync("aria-busy", "false");
        await page.UnrouteAsync("**/api/locations/search?*");
        await page.RouteAsync("**/api/locations/search?*", r => r.AbortAsync("internetdisconnected"));
        await page.GetByRole(AriaRole.Combobox).FillAsync("Berlin");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("Немає зв’язку");
        await page.UnrouteAsync("**/api/locations/search?*");
        await GuestBrowserTests.SearchKyiv(page);
    }

    [BrowserTheory]
    [InlineData(1920)]
    [InlineData(768)]
    [InlineData(360)]
    public async Task CompactWeatherUsesPerMetricSourcePopoverAndRequiredCredits(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"ux-empty-{width}.png"),
                FullPage = true
            }
        );
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var json = JsonNode.Parse(await response.TextAsync())!;
            foreach (var point in json["points"]!.AsArray())
            {
                point!["metrics"]!["windSpeed"]!["sourceCount"] = 2;
                point["metrics"]!["windSpeed"]!["sourceIds"] = new JsonArray("OpenMeteo", "MetNorway");
                point["reducedSources"] = true;
            }

            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = json.ToJsonString()
            });
        });
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("Kyiv");
        await Expect(page.GetByRole(AriaRole.Option)).ToBeVisibleAsync();
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"ux-search-{width}.png"),
                FullPage = true
            }
        );
        await input.PressAsync("Enter");
        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        Assert.Equal(0, await page.Locator(".day-range,#dailyScope,.method-note").CountAsync());
        Assert.DoesNotContain("Менше шуму", await page.Locator("body").InnerTextAsync());
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Найближчий прогноз");
        await Expect(page.GetByRole(AriaRole.Tab)).ToHaveCountAsync(5);
        Assert.Equal(0, await page.Locator("#timeline .offset").CountAsync());
        await Expect(page.Locator("#timeZone")).ToContainTextAsync("Europe/Kyiv");
        await page.Locator("#weatherDetails > summary").ClickAsync();
        var info = page.GetByRole(AriaRole.Button, new()
        {
            Name = "Пояснення: Вітер",
            Exact = true
        });
        await info.FocusAsync();
        var popup = page.Locator(".source-popover:popover-open");
        await Expect(popup).ToBeVisibleAsync();
        await Expect(popup).ToContainTextAsync("руху повітря");
        await Expect(popup).ToContainTextAsync("руху повітря");
        await Expect(popup).Not.ToContainTextAsync("OpenWeather");
        await Expect(popup).Not.ToContainTextAsync("WeatherAPI");
        await Expect(page.Locator("[data-metric=windSpeed] .source-count")).ToContainTextAsync("руху повітря");
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"ux-sources-{width}.png"),
                FullPage = true
            }
        );
        var bounds = await popup.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.True(bounds.X >= 0 && bounds.X + bounds.Width <= width);
        await info.PressAsync("Escape");
        await Expect(page.Locator(".source-popover:popover-open")).ToHaveCountAsync(0);
        await Expect(page.Locator("#sourceContent a[href='https://www.weatherapi.com/']"))
            .ToContainTextAsync("Powered by WeatherAPI.com");
        await Expect(page.Locator("#sourceContent a[href='https://creativecommons.org/licenses/by/4.0/']"))
            .ToBeVisibleAsync();
        await Expect(page.Locator("#sourceContent")).ToContainTextAsync("Дані узгоджено сервісом MeteoAgregat.");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        await page.GetByRole(AriaRole.Tab).Nth(4).ClickAsync();
        await Expect(page.Locator("#timeline button")).ToHaveCountAsync(8);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task GeolocationKeepsDeviceCoordinatesAndShowsHonestAccuracyWithoutReverseDependency()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        await context.GrantPermissionsAsync(["geolocation"]);
        await context.SetGeolocationAsync(
            new()
            {
                Latitude = 50.46f,
                Longitude = 30.54f,
                Accuracy = 2500,
            }
        );
        var page = await context.NewPageAsync();
        var external = new List<string>();
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).Host != "localhost")
                external.Add(new Uri(request.Url).Host);
        };
        await page.GotoAsync("/");
        var pending = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.Locator("#geolocate").ClickAsync();
        await page.Locator("#confirmLocation").ClickAsync();
        var response = await pending;
        using var json = JsonDocument.Parse(await response.TextAsync());
        var location = json.RootElement.GetProperty("location");
        Assert.InRange(Math.Abs(location.GetProperty("latitude").GetDecimal() - 50.46m), 0, .0001m);
        Assert.InRange(Math.Abs(location.GetProperty("longitude").GetDecimal() - 30.54m), 0, .0001m);
        Assert.NotEqual(50.4546m, location.GetProperty("latitude").GetDecimal());
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync("±2500 м");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync("приблизно");
        Assert.Empty(external);
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath("ux-geolocation-360.png"),
                FullPage = true
            }
        );
    }

    [BrowserFact]
    public async Task IntervalThatBecamePastDisappearsWithoutChangingGridOrFetchingProviders()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var json = JsonNode.Parse(await response.TextAsync())!;
            var first = DateTimeOffset.Parse(json["points"]![0]!["validAtUtc"]!.GetValue<string>());
            var served = first.AddSeconds(-2);
            json["servedAtUtc"] = served.ToString("O");
            json["collectionStartedAtUtc"] = served.ToString("O");
            json["expiresAtUtc"] = served.AddMinutes(30).ToString("O");
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = json.ToJsonString()
            });
        });
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("11:00");
        await Expect(page.Locator("#slotTime"))
            .ToContainTextAsync("Найближчі модельні дані · 11:00", new()
            {
                Timeout = 5000
            });
        await Expect(page.Locator("#timeline button.past-slot"))
            .ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("^11:00.*Розрахунок погоди"));
        await Expect(page.Locator("#timeline button:not(.past-slot)").First)
            .ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("^14:00"));
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonBodyCancellationKeepsTimeoutAndCallerAbortDistinct(bool callerAbort)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var result = await page.EvaluateAsync<string>(
            """
            async callerAbort => {
              const {request}=await import('/assets/react/client.js'), original=window.fetch, controller=new AbortController();
              window.fetch=async (url,options)=>new Response(new ReadableStream({start(stream){options.signal.addEventListener('abort',()=>stream.error(new DOMException('Canceled','AbortError')))}}),{headers:{'content-type':'application/json'}});
              try { if(callerAbort)setTimeout(()=>controller.abort(),20); await request('/api/locations/search?q=Kyiv',{timeout:callerAbort?1000:20,signal:controller.signal});return 'unexpected'; }
              catch(error){return error.name==='AbortError'?'caller_abort':error.code;}
              finally{window.fetch=original;}
            }
            """,
            callerAbort
        );
        Assert.Equal(callerAbort ? "caller_abort" : "timeout", result);
    }

    [BrowserFact]
    public async Task TouchSelectionWorksOnNarrowScreen()
    {
        await fixture.Reset();
        await using var context = await fixture.Browser.NewContextAsync(
            new()
            {
                BaseURL = fixture.BaseUrl,
                IgnoreHTTPSErrors = true,
                HasTouch = true,
                IsMobile = true,
                ViewportSize = new()
                {
                    Width = 360,
                    Height = 800
                },
            }
        );
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Combobox).FillAsync("Berlin");
        await page.GetByRole(AriaRole.Option).TapAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Berlin");
    }
}
