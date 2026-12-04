using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class TimelineBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private static DateTimeOffset Evening(int utcHour, int minute = 0) =>
        new(2026, 11, 13, utcHour, minute, 0, TimeSpan.Zero);

    [BrowserFact]
    public async Task RoundedNegativeZeroIsHiddenInCardTimelineDetailsAndAccessibleNames()
    {
        await fixture.Reset(Evening(19));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var body = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            void Replace(System.Text.Json.Nodes.JsonNode? node)
            {
                if (node is System.Text.Json.Nodes.JsonObject obj)
                {
                    foreach (var pair in obj.ToArray())
                    {
                        if (pair.Key is "temperatureC" or "feelsLikeC")
                            obj[pair.Key] = -0.2;
                        else if (pair.Key.Equals("temperature", StringComparison.OrdinalIgnoreCase)
                            || pair.Key.Equals("feelsLike", StringComparison.OrdinalIgnoreCase))
                        {
                            if (pair.Value is System.Text.Json.Nodes.JsonObject metric)
                                metric["value"] = -0.2;
                        }
                        Replace(pair.Value);
                    }
                }
                else if (node is System.Text.Json.Nodes.JsonArray array)
                    foreach (var child in array)
                        Replace(child);
            }
            Replace(body);
            await route.FulfillAsync(new()
            {
                Response = response,
                Body = body.ToJsonString()
            });
        });
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("0°");
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("[data-metric=temperature]")).ToContainTextAsync("0°");
        foreach (var tile in await page.Locator("#timeline button").AllAsync())
        {
            await Expect(tile.Locator("strong")).ToHaveTextAsync("0°");
            Assert.DoesNotContain("-0°", await tile.GetAttributeAsync("aria-label"));
            await tile.ClickAsync();
            await Expect(page.Locator("#temperature")).ToHaveTextAsync("0°");
        }
        Assert.DoesNotContain("-0°", await page.Locator("body").InnerTextAsync());
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "°F",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("32°");
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(360, false)]
    [InlineData(1920, true)]
    public async Task CompactNowButtonPreservesAccessibleStates(int width, bool dark)
    {
        await fixture.Reset(Evening(19));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new()
        {
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var button = page.Locator("#nearestNow");
        await Expect(button).ToHaveTextAsync("Зараз");
        await Expect(button).ToHaveAttributeAsync("aria-label", "Показати прогноз для проміжку, найближчого до поточного часу");
        await Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(button).ToBeDisabledAsync();
        await Expect(button).ToHaveCSSAsync("text-decoration-line", "none");
        await Expect(page.GetByText("Найближче до зараз", new()
        {
            Exact = true
        })).ToHaveCountAsync(0);
        var active = await button.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor");
        await button.HoverAsync();
        Assert.Equal(active, await button.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await page.Locator("#timeline button.past-slot").ClickAsync();
        await Expect(button).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(button).ToBeEnabledAsync();
        var normal = await button.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor");
        Assert.NotEqual(active, normal);
        await button.HoverAsync();
        Assert.NotEqual(normal, await button.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await button.FocusAsync();
        await button.PressAsync("Tab");
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(button).ToBeFocusedAsync();
        Assert.True(await button.EvaluateAsync<bool>("el=>el.matches(':focus-visible') && parseFloat(getComputedStyle(el).outlineWidth)>=2"));
        await button.PressAsync("Enter");
        await Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(button).ToBeDisabledAsync();
        var box = await button.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.InRange(box.Width, 40, 100);
        Assert.True(box.Height >= (width == 360 ? 40 : 32));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(19, "Найближчі модельні дані · 20:00")]
    [InlineData(20, "Найближчий прогноз · 23:00")]
    public async Task DefaultPointUsesClosestAvailableInstantOnEitherSide(int utcHour, string label)
    {
        await fixture.Reset(Evening(utcHour));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync(label);
        await Expect(page.Locator("#nearestNow")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator("#timeline .time-slot")).ToHaveCountAsync(8);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task MissingClosestTemperatureLeavesVisibleGapAndChoosesNextAvailable()
    {
        await fixture.Reset(Evening(19));
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#slotTime")).ToHaveTextAsync("Найближчий прогноз · 23:00 · ближча точка недоступна");
        var gap = page.Locator("#timeline .unavailable-slot").Filter(new()
        {
            HasText = "20:00"
        });
        await Expect(gap).ToContainTextAsync("Дані недоступні");
        await Expect(page.Locator("#timeline button[aria-pressed=true]")).ToContainTextAsync("23:00");
    }

    [BrowserFact]
    public async Task EqualDistanceUsesEarlierUtcInstantEvenIfLocalLabelsAreIdentical()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var times = await page.EvaluateAsync<string[]>(
            """
            async () => {
              const {nearestPoint,timeLabel}=await import('/assets/react/client.js');
              const rows=['2020-03-08T00:00:00+11:00','2020-03-08T00:00:00+08:00']
                .map(localTimeWithOffset=>({localTimeWithOffset,at:Date.parse(localTimeWithOffset),available:true}));
              const tie=(rows[0].at+rows[1].at)/2;
              return [nearestPoint([...rows].reverse(),tie),nearestPoint(rows,tie+1)]
                .map(p=>timeLabel(p).time+' '+timeLabel(p).offset);
            }
            """
        );
        Assert.Equal(new[] { "00:00 UTC+11:00", "00:00 UTC+08:00" }, times);
    }

    [BrowserFact]
    public async Task NowReturnsFromOtherDayAndManualNearestRemainsExplicit()
    {
        await fixture.Reset(Evening(19));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var button = page.Locator("#nearestNow");
        await Expect(button).ToBeDisabledAsync();
        await page.Locator("#timeline button[aria-pressed=true]").ClickAsync();
        await Expect(button).ToBeEnabledAsync();
        await button.ClickAsync();
        await Expect(button).ToBeDisabledAsync();
        await page.GetByRole(AriaRole.Tab).Nth(3).ClickAsync();
        await Expect(button).ToBeVisibleAsync();
        await Expect(button).ToBeEnabledAsync();
        await button.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Tab).First).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(button).ToBeDisabledAsync();
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturningVisibleSynchronizesWithoutProviderRefresh(bool manual)
    {
        await fixture.Reset(Evening(19, 29));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        if (manual)
            await page.Locator("#timeline button[aria-pressed=true]").ClickAsync();
        await page.EvaluateAsync("""
            () => {
              const original=performance.now.bind(performance);
              Object.defineProperty(performance,'now',{configurable:true,value:()=>original()+120000});
              Object.defineProperty(document,'visibilityState',{configurable:true,value:'visible'});
              document.dispatchEvent(new Event('visibilitychange'));
            }
            """);
        await Expect(page.Locator("#slotTime")).ToHaveTextAsync(manual ? "Розрахунок погоди на 20:00" : "Найближчий прогноз · 23:00");
        if (manual)
            await Expect(page.Locator("#nearestNow")).ToBeEnabledAsync();
        else
            await Expect(page.Locator("#nearestNow")).ToBeDisabledAsync();
        Assert.Equal(4, fixture.ProviderCalls);
        await page.EvaluateAsync("""
            () => {
              const original=performance.now.bind(performance);
              Object.defineProperty(performance,'now',{configurable:true,value:()=>original()+3600000});
              document.dispatchEvent(new Event('visibilitychange'));
            }
            """);
        await Expect(page.Locator("#weatherState")).ToContainTextAsync("Строк актуальності");
        await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task MidpointSwitchesAutomaticallyAndManualSelectionSurvivesUntilOptIn()
    {
        await fixture.Reset(Evening(19, 29));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Найближчі модельні дані · 20:00");
        await page.Clock.FastForwardAsync(62_000);
        await Expect(page.Locator("#slotTime")).ToHaveTextAsync("Найближчий прогноз · 23:00");
        await page.Locator("#timeline button.past-slot").ClickAsync();
        await Expect(page.Locator("#slotTime")).ToHaveTextAsync("Розрахунок погоди на 20:00");
        await Expect(page.Locator("#nearestNow")).ToHaveAttributeAsync("aria-pressed", "false");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "°F",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("37°");
        await page.Clock.FastForwardAsync(62_000);
        await Expect(page.Locator("#timeline button.past-slot")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.Locator("#nearestNow").ClickAsync();
        await Expect(page.Locator("#nearestNow")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator("#slotTime")).ToHaveTextAsync("Найближчий прогноз · 23:00");
        Assert.Equal(4, fixture.ProviderCalls);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [BrowserFact]
    public async Task ServerDateRolloverInvalidatesYesterdayAndRefreshRestoresToday()
    {
        var at = Evening(21, 59);
        await fixture.Reset(at);
        fixture.Mode = "today-model";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Clock.FastForwardAsync(61_000);
        await Expect(page.Locator("#weatherState")).ToContainTextAsync("Настав новий день");
        await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Повторити запит"
        }).ClickAsync();
        await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Tab).First).ToContainTextAsync("14 лист.");
        Assert.Equal(8, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task CompleteDayKeepsAllSlotsDetailsAndFutureConsensus()
    {
        await fixture.Reset(Evening(13));
        fixture.Mode = "full-models";
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#timeline button")).ToHaveCountAsync(8);
        await Expect(page.Locator("#timeline .unavailable-slot")).ToHaveCountAsync(0);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Найближчі модельні дані · 14:00");
        for (var i = 0; i < 8; i++)
        {
            var tile = page.Locator("#timeline button").Nth(i);
            await tile.ClickAsync();
            await Expect(tile).ToHaveAttributeAsync("aria-pressed", "true");
            if (i < 5)
            {
                var info = page.Locator("#temperatureSource")
                    .GetByRole(AriaRole.Button, new()
                    {
                        Name = "Пояснення: Температура",
                        Exact = true
                    });
                await info.ClickAsync();
                await Expect(page.Locator(".source-popover:popover-open"))
                    .ToContainTextAsync("Розрахункова температура");
                await info.PressAsync("Escape");
                if (!await page.Locator("#weatherDetails").EvaluateAsync<bool>("el=>el.open"))
                    await page.Locator("#weatherDetails > summary").ClickAsync();
                await Expect(page.Locator("[data-metric=humidity]")).ToContainTextAsync("62%");
                await Expect(page.Locator("#temperature")).ToHaveTextAsync((2 + i * 3) + "°");
            }
            else
                await Expect(page.Locator("#temperatureSource")).ToContainTextAsync("Розрахункова температура");
        }

        Assert.Equal(4, fixture.ProviderCalls);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [BrowserFact]
    public async Task SparseDayShowsOldModelTimeWithoutCallingItCurrentWeather()
    {
        await fixture.Reset(Evening(19));
        fixture.Mode = "model-gaps";
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#timeline .time-slot")).ToHaveCountAsync(8);
        await Expect(page.Locator("#timeline .unavailable-slot")).ToHaveCountAsync(7);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Розрахунок погоди на 14:00");
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Новіших даних немає");
        Assert.DoesNotContain("погода зараз", await page.Locator("#slotTime").InnerTextAsync());
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("14°");
        await page.Locator("#timeline button").ClickAsync();
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Розрахунок погоди на 14:00");
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetExpiryOnlyCapsDisplayWhenMetContributes(bool contributes)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var json = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            var served = DateTimeOffset.Parse(json["servedAtUtc"]!.GetValue<string>());
            foreach (var provider in json["providerResults"]!.AsArray())
                if (provider!["provider"]!.GetValue<string>() == "MetNorway")
                    provider["source"]!["httpExpiresAtUtc"] = served.AddMinutes(10).ToString("O");
            if (!contributes)
                foreach (var point in json["points"]!.AsArray())
                {
                    foreach (var metric in point!["metrics"]!.AsObject())
                        metric.Value!["sourceIds"] = new System.Text.Json.Nodes.JsonArray(
                            "OpenMeteo",
                            "OpenWeather",
                            "WeatherApi"
                        );
                    point["conditionProvenance"]!["sourceIds"] = new System.Text.Json.Nodes.JsonArray("OpenMeteo");
                }

            await route.FulfillAsync(new()
            {
                Response = response,
                Body = json.ToJsonString()
            });
        });
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Clock.FastForwardAsync(11 * 60000);
        if (contributes)
            await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        else
            await Expect(page.Locator("#forecast")).ToBeVisibleAsync();
        Assert.Equal(4, fixture.ProviderCalls);
    }
}
