using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class SolarBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData(11, false)]
    [InlineData(7, true)]
    public async Task PastMedianSolarAndDayNightSurviveSqlCache(int month, bool authenticated)
    {
        var at = new DateTimeOffset(2026, month, 19, 15, 10, 0, TimeSpan.Zero);
        await fixture.Reset(at);
        fixture.Mode = "solar";
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        if (authenticated)
        {
            var email = Guid.NewGuid().ToString("N") + "@example.invalid";
            await page.GotoAsync("/register.html");
            await page.Locator("#displayName").FillAsync("Перевірка");
            await page.Locator("#email").FillAsync(email);
            await page.Locator("#password").FillAsync("Browser!Fixture42");
            await page.Locator("#confirmPassword").FillAsync("Browser!Fixture42");
            await page.Locator("#acceptedTerms").CheckAsync();
            await page.GetByRole(AriaRole.Button, new()
            {
                Name = "Створити акаунт",
                Exact = true
            }).ClickAsync();
            await page.WaitForURLAsync(url =>
                new Uri(url).AbsolutePath == "/login.html"
                && new Uri(url).Query.StartsWith("?registered=1", StringComparison.Ordinal)
            );
            await page.Locator("#email").FillAsync(email);
            await page.Locator("#password").FillAsync("Browser!Fixture42");
            await page.GetByRole(AriaRole.Button, new()
            {
                Name = "Увійти",
                Exact = true
            }).ClickAsync();
            await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
        }

        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Combobox).FillAsync("Житомир");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#timeline .time-slot")).ToHaveCountAsync(8);
        await Expect(page.Locator("#slotTime")).ToContainTextAsync(month == 11 ? "17:00" : "18:00");
        await Expect(page.Locator("#temperatureSource")).ToContainTextAsync("Розрахункова температура");
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("10°");
        await Expect(page.Locator("#solarDay")).ToContainTextAsync(month == 11 ? "16:15" : "21:00");
        await Expect(page.Locator("#solarDay")).ToContainTextAsync("Розрахункові часи");
        await Expect(page.Locator("#conditionIcon [fill='#c3d6fa']")).ToHaveCountAsync(month == 11 ? 1 : 0);
        await Expect(page.Locator("#conditionIcon [fill='#ffd36f']")).ToHaveCountAsync(month == 7 ? 1 : 0);
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("25%");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync(month == 11 ? "16:00" : "17:00");
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("[data-metric=temperature]")).ToContainTextAsync("Розрахункова температура");
        await Expect(page.Locator("[data-metric=temperature]")).ToContainTextAsync("Розрахункова температура");
        await page.Locator("[data-unit=F]").ClickAsync();
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("50°");
        var hit = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.ReloadAsync();
        using var json = JsonDocument.Parse(await (await hit).TextAsync());
        Assert.True(json.RootElement.GetProperty("cacheHit").GetBoolean());
        Assert.Equal(5, json.RootElement.GetProperty("solarDays").GetArrayLength());
        Assert.Equal(4, fixture.ProviderCalls);
        await page.GetByRole(AriaRole.Tab).Last.ClickAsync();
        await Expect(page.Locator("#solarDay")).ToContainTextAsync(month == 11 ? "16:15" : "21:00");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [BrowserTheory]
    [InlineData("solar-fallback")]
    [InlineData("solar-missing")]
    public async Task AstronomyFallbackAndUnavailableDaysRemainExplicit(string mode)
    {
        await fixture.Reset();
        fixture.Mode = mode;
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Combobox).FillAsync("Житомир");
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#solarDay")).ToContainTextAsync("Розрахункові часи");
        await page.GetByRole(AriaRole.Tab).Last.ClickAsync();
        await Expect(page.Locator("#solarDay")).ToContainTextAsync("Немає даних");
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task UnknownDayAndUnknownConditionUseNeutralIcons()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var condition = "Clear";
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var forecast = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            foreach (var point in forecast["points"]!.AsArray())
            {
                point!["condition"] = condition;
                point["isDay"] = null;
            }

            await route.FulfillAsync(new()
            {
                Response = response,
                Body = forecast.ToJsonString()
            });
        });
        foreach (var value in new[] { "Clear", "PartlyCloudy", "Unknown" })
        {
            condition = value;
            await GuestBrowserTests.SearchKyiv(page);
            await Expect(page.Locator("#condition"))
                .ToContainTextAsync(
                    value switch
                    {
                        "Clear" => "Ясно",
                        "PartlyCloudy" => "Мінлива хмарність",
                        _ => "Стан погоди невідомий",
                    }
                );
            await Expect(page.Locator("#conditionIcon svg")).ToBeVisibleAsync();
            var svg = await page.Locator("#conditionIcon").InnerHTMLAsync();
            Assert.DoesNotContain("#ffd36f", svg);
            Assert.DoesNotContain("#c3d6fa", svg);
        }
    }
}
