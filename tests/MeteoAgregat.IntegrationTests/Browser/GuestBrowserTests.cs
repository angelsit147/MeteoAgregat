using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class GuestBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    internal static async Task SearchKyiv(IPage page)
    {
        await CausalTrace.Action(page, "action.before-fill");
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await page.GetByRole(AriaRole.Option).Filter(new()
        {
            HasText = "Київ"
        }).ClickAsync();
        await CausalTrace.Action(page, "action.after-click");
        try
        {
            await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
            await CausalTrace.Action(page, "action.title-visible");
        }
        catch
        {
            await CausalTrace.Action(page, "action.title-failed");
            throw;
        }
    }

    [BrowserFact]
    public async Task GuestWeatherFlow()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Expect(page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Знайдіть своє місто"
        })).ToBeVisibleAsync();
        await SearchKyiv(page);
        await Expect(page.GetByRole(AriaRole.Tab)).ToHaveCountAsync(5);
        Assert.Equal(4, fixture.ProviderCalls);
        await page.GetByRole(AriaRole.Tab).Nth(2).ClickAsync();
        await page.GetByRole(AriaRole.Tab).Nth(4).ClickAsync();
        await Expect(page.Locator("#timeline button")).ToHaveCountAsync(8);
        var before = await page.Locator("#temperature").TextContentAsync();
        await page.Locator("#timeline button").Nth(1).ClickAsync();
        Assert.NotEqual(before, await page.Locator("#temperature").TextContentAsync());
        await page.Locator("[data-unit=F]").ClickAsync();
        Assert.Equal(4, fixture.ProviderCalls);
        await Expect(page.Locator("#feelsLike")).ToContainTextAsync("Відчувається");
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("[data-metric=windSpeed]")).ToContainTextAsync("м/с");
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath("weather-1920.png"),
            FullPage = true
        });
    }

    [BrowserFact]
    public async Task SearchAndErrors()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var calls = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.Contains("/api/locations/search", StringComparison.Ordinal))
                Interlocked.Increment(ref calls);
        };
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("Ки");
        await page.WaitForTimeoutAsync(250);
        Assert.Equal(0, calls);
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        Assert.Equal(1, calls);
        await input.PressAsync("ArrowDown");
        await input.PressAsync("Escape");
        await Expect(page.GetByRole(AriaRole.Listbox)).ToBeHiddenAsync();
        await input.FillAsync("Springfield");
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(2);
        await input.PressAsync("ArrowUp");
        await input.PressAsync("Enter");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Springfield Missouri");
        await input.FillAsync("Nothing matches");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("Нічого не знайдено");
        await input.FillAsync("error");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("недоступний");
    }

    [BrowserFact]
    public async Task StorageAndGeo()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.GrantPermissionsAsync(["geolocation"]);
        await context.SetGeolocationAsync(new()
        {
            Latitude = 50.45f,
            Longitude = 30.52f
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Моя локація"
        }).ClickAsync();
        await page.Locator("#confirmLocation").ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Очистити",
            Exact = true
        }).ClickAsync();
        await page.ReloadAsync();
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(0);
    }

    [BrowserTheory]
    [InlineData(1920)]
    [InlineData(768)]
    [InlineData(360)]
    public async Task ResponsiveAndSecurity(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync("/");
        await SearchKyiv(page);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        Assert.Contains("script-src 'self'", (await response!.AllHeadersAsync())["content-security-policy"]);
        await page.GetByRole(AriaRole.Tab).First.PressAsync("ArrowRight");
        await Expect(page.GetByRole(AriaRole.Tab).Nth(1)).ToBeFocusedAsync();
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"weather-{width}.png"),
                FullPage = true
            }
        );
    }

    [BrowserFact]
    public async Task LatestSearchAndForecastWinWithoutLeakingHtml()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("slow");
        await page.WaitForTimeoutAsync(600);
        await input.FillAsync("Kyiv");
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        await page.WaitForTimeoutAsync(1300);
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("Київ");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            await Task.Delay(700);
            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException) { }
        });
        await input.FillAsync("Lviv");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await input.FillAsync("Kyiv");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.WaitForTimeoutAsync(800);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.UnrouteAsync("**/api/forecasts?*");
        await page.RouteAsync("**/api/locations/search?*", route =>
            route.FulfillAsync(
                new()
                {
                    ContentType = "application/json",
                    Body =
                        "[{\"provider\":\"open-meteo\",\"externalId\":\"703448\",\"name\":\"<img src=x onerror=alert(1)>\",\"country\":\"Україна\"}]",
                }
            )
        );
        await input.FillAsync("Xss query");
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("<img");
        Assert.Equal(0, await page.Locator(".search-results img").CountAsync());
    }

    [BrowserFact]
    public async Task HistoryCapacityDedupClearAndBlockedStorage()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        for (var i = 0; i < 6; i++)
        {
            var lat = 40 + i;
            var id = await page.EvaluateAsync<string>(
                "async p => { const a=await import('/assets/react/client.js');const l=await a.request('/api/locations/resolve',{method:'POST',body:{lat:p,lon:30}}); return l.locationId; }",
                lat
            );
            await page.GotoAsync("/?locationId=" + id);
            await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        }

        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(5);
        await page.Locator("#history .location-item").First.ClickAsync();
        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(5);
        await page.Locator("#clearHistory").ClickAsync();
        await page.ReloadAsync();
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(0);
        await using var blocked = await fixture.Context();
        await blocked.AddInitScriptAsync(
            "Object.defineProperty(window,'localStorage',{get(){throw new DOMException('blocked','SecurityError')}})"
        );
        var other = await blocked.NewPageAsync();
        await other.GotoAsync("/");
        await SearchKyiv(other);
        await Expect(other.Locator("#history .location-item")).ToHaveCountAsync(1);
        await other.Locator("[data-unit=F]").ClickAsync();
        await Expect(other.Locator("[data-unit=F]")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [BrowserTheory]
    [InlineData("partial")]
    [InlineData("degraded")]
    [InlineData("unavailable")]
    public async Task TimeAndQuality(string mode)
    {
        await fixture.Reset();
        fixture.Mode = mode;
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        if (mode == "unavailable")
        {
            await Expect(page.Locator("#weatherState")).ToContainTextAsync("Сервіс тимчасово недоступний");
            return;
        }

        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        await Expect(page.Locator("#quality")).ToContainTextAsync(mode == "partial" ? "Неповні дані" : "Менше джерел");
        if (mode == "partial")
        {
            await Expect(page.Locator("#timeline .unavailable-slot").Filter(new()
            {
                HasText = "11:00"
            }))
                .ToContainTextAsync("Дані недоступні");
            await Expect(page.Locator("#slotTime")).ToContainTextAsync("14:00 · ближча точка недоступна");
            await Expect(page.Locator("#temperature")).ToHaveTextAsync("13°");
        }
        else
            await Expect(page.Locator("#temperatureSource")).ToContainTextAsync("Розрахункова температура");
        await Expect(page.Locator("#sourceContent")).ToContainTextAsync("MET Norway");
        await Expect(page.Locator("#sourceContent")).ToContainTextAsync("узгоджено");
    }

    [BrowserFact]
    public async Task SearchRateLimitAndDeniedOrTimedOutGeolocationRemainUsable()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.RouteAsync("**/api/locations/search?*", route =>
            route.FulfillAsync(
                new()
                {
                    Status = 429,
                    ContentType = "application/problem+json",
                    Headers = new Dictionary<string, string> { ["Retry-After"] = "2" },
                    Body = "{\"title\":\"Забагато запитів\"}",
                }
            )
        );
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("2 с");
        await page.UnrouteAsync("**/api/locations/search?*");
        await page.EvaluateAsync("() => {navigator.geolocation.getCurrentPosition=(ok,fail)=>fail({code:1})}");
        await page.Locator("#geolocate").ClickAsync();
        await Expect(page.Locator("#notice")).ToContainTextAsync("відхилено");
        await page.EvaluateAsync("() => {navigator.geolocation.getCurrentPosition=(ok,fail)=>fail({code:3})}");
        await page.Locator("#geolocate").ClickAsync();
        await Expect(page.Locator("#notice")).ToContainTextAsync("вичерпано");
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
    }

    [BrowserFact]
    public async Task ApiLocalDatesOffsetsAndDaySelectionIgnoreDeviceZone()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(zone: "Pacific/Honolulu");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await SearchKyiv(page);
        await Expect(page.Locator("#timeZone")).ToContainTextAsync("UTC+02:00");
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Найближчий прогноз");
        var labels = await page.GetByRole(AriaRole.Tab).AllTextContentsAsync();
        Assert.Contains("13 лист.", labels[0]);
        await page.GetByRole(AriaRole.Tab).Nth(4).ClickAsync();
        Assert.Equal(4, fixture.ProviderCalls);
        var utc = await page.EvaluateAsync<string>(
            "async()=>{const m=await import('/assets/react/client.js');return m.timeLabel({localTimeWithOffset:'2026-11-01T01:00:00-04:00'}).offset+' / '+m.timeLabel({localTimeWithOffset:'2026-11-01T01:00:00-05:00'}).offset}"
        );
        Assert.Equal("UTC-04:00 / UTC-05:00", utc);
    }

    [BrowserTheory]
    [InlineData("Kyiv", "2026-10-24T20:10:00Z", "UTC+03:00", "UTC+02:00")]
    [InlineData("Springfield", "2026-10-31T20:10:00Z", "UTC-04:00", "UTC-05:00")]
    public async Task RealApiGridAcrossDstKeepsOffsetsAndFiveLocalDates(
        string query,
        string at,
        string before,
        string after
    )
    {
        await fixture.Reset(DateTimeOffset.Parse(at));
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Combobox).FillAsync(query);
        await page.GetByRole(AriaRole.Option).First.ClickAsync();
        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Tab)).ToHaveCountAsync(5);
        await page.GetByRole(AriaRole.Tab).Nth(0).ClickAsync();
        var first = string.Join(
            " ",
            await page.Locator("#timeline button")
                .EvaluateAllAsync<string[]>("nodes=>nodes.map(n=>n.getAttribute('aria-label'))")
        );
        await page.GetByRole(AriaRole.Tab).Nth(1).ClickAsync();
        var text =
            first
            + string.Join(
                " ",
                await page.Locator("#timeline button")
                    .EvaluateAllAsync<string[]>("nodes=>nodes.map(n=>n.getAttribute('aria-label'))")
            );
        Assert.Contains(before, text);
        Assert.Contains(after, text);
    }

    [BrowserFact]
    public async Task LowerBoundsEmptyDayAndExpiryNeverBecomeInventedExactData()
    {
        await fixture.Reset();
        fixture.Mode = "lowerbound";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("[data-metric=visibility] .metric-value-row > strong")).ToHaveTextAsync("–");
        await Expect(page.Locator("[data-metric=visibility]")).ToContainTextAsync("нижня межа");
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var json = JsonDocument.Parse(await response.TextAsync());
            var data = System.Text.Json.Nodes.JsonNode.Parse(json.RootElement.GetRawText())!;
            var date = data["days"]![4]!["localDate"]!.GetValue<string>();
            data["points"] = new System.Text.Json.Nodes.JsonArray(
                data["points"]!
                    .AsArray()
                    .Where(x => x!["localDate"]!.GetValue<string>() != date)
                    .Select(x => x!.DeepClone())
                    .ToArray()
            );
            data["days"]![4]!["pointTimesUtc"] = new System.Text.Json.Nodes.JsonArray();
            data["expiresAtUtc"] = DateTimeOffset
                .Parse(data["servedAtUtc"]!.GetValue<string>())
                .AddSeconds(3)
                .ToString("O");
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = data.ToJsonString()
            });
        });
        await page.Locator("#refresh").ClickAsync();
        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Tab).Nth(4).ClickAsync();
        await Expect(page.Locator("#dayEmpty")).ToBeVisibleAsync();
        await Expect(page.Locator("#weatherState")).ToContainTextAsync("потребує оновлення", new()
        {
            Timeout = 6000
        });
    }

    [BrowserFact]
    public async Task CorruptStorageNetworkAndClientTimeoutFailSafely()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync("localStorage.setItem('meteo.history.v1','{broken')");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(0);
        await page.RouteAsync("**/api/locations/search?*", route => route.AbortAsync("internetdisconnected"));
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await Expect(page.Locator(".search-status")).ToContainTextAsync("Немає зв’язку");
        await page.UnrouteAsync("**/api/locations/search?*");
        await page.RouteAsync("**/api/locations/search?*", async route =>
        {
            await Task.Delay(300);
            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException) { }
        });
        var code = await page.EvaluateAsync<string>(
            "async()=>{const a=await import('/assets/react/client.js');try{await a.request('/api/locations/search?q=Kyiv',{timeout:30});return 'unexpected'}catch(e){return e.code}}"
        );
        Assert.Equal("timeout", code);
        await page.UnrouteAsync("**/api/locations/search?*");
        await GuestBrowserTests.SearchKyiv(page);
    }
}
