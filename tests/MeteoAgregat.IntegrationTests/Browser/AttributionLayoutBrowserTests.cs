using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class AttributionLayoutBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    public static IEnumerable<object[]> Widths() =>
        new[] { 320, 360, 390, 768, 799, 800, 801, 960, 1024, 1280, 1920 }
            .SelectMany(width => new[] { false, true }.Select(authenticated => new object[] { width, authenticated }));

    [BrowserTheory]
    [MemberData(nameof(Widths))]
    public async Task SingleCreditsFollowSidebarOnlyWhenLayoutStacks(int width, bool authenticated)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var forecastRequests = 0;
        var forecastFailures = 0;
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath == "/api/forecasts")
                forecastRequests++;
        };
        page.RequestFailed += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath == "/api/forecasts")
                forecastFailures++;
        };
        await page.EmulateMediaAsync(new()
        {
            ColorScheme = (width == 320) != authenticated ? ColorScheme.Dark : ColorScheme.Light
        });
        await page.GotoAsync("/");
        await Expect(page.Locator("#sources")).ToHaveCountAsync(0);
        await Expect(page.Locator(".weather-credit-short")).ToHaveCountAsync(0);
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(0);
        if (authenticated)
            await GeolocationAccessBrowserTests.SignIn(page);
        var response = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await page.GetByRole(AriaRole.Option).Filter(new()
        {
            HasText = "Київ"
        }).ClickAsync();
        try
        {
            Assert.True((await response).Ok);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine(
                $"FORECAST_BROWSER width={width} authenticated={authenticated} requests={forecastRequests} failedRequests={forecastFailures} providerCalls={fixture.ProviderCalls}"
            );
            await SqlFixtureTrace.Sample(fixture.Sql.ConnectionString, fixture.Sql.DatabaseId);
            throw;
        }
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await Check();
        if (authenticated)
        {
            await page.Locator("#favoriteButton").ClickAsync();
            await Expect(page.Locator("#favorites .favorite-row")).ToHaveCountAsync(1);
        }
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(1);
        await page.EvaluateAsync("() => { for(const el of document.querySelectorAll('#locationTitle,#history .location-item strong,#favorites .location-item strong')) el.textContent='Дуже довга назва населеного пункту для перевірки адаптивного перенесення тексту'; }");
        await Check();
        await page.Locator("#clearHistory").ClickAsync();
        await Expect(page.Locator("#history .location-item")).ToHaveCountAsync(0);
        await Check();
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath($"attribution-{width}-{authenticated}.png"),
            FullPage = true
        });

        async Task Check()
        {
            var credit = page.Locator("#sources");
            await Expect(page.Locator(".weather-credit-short")).ToHaveCountAsync(0);
            await Expect(page.GetByText("Погодні дані:", new()
            {
                Exact = false
            })).ToHaveCountAsync(0);
            await Expect(credit).ToHaveCountAsync(1);
            await Expect(credit).ToBeVisibleAsync();
            await Expect(credit.Locator("img[alt=OpenWeather]")).ToBeVisibleAsync();
            await Expect(credit).ToContainTextAsync("Powered by WeatherAPI.com");
            await Expect(credit).ToContainTextAsync("MET Norway");
            await Expect(credit.Locator("a[href='https://creativecommons.org/licenses/by/4.0/']")).ToBeVisibleAsync();
            await Expect(credit.Locator("a[href='https://openweathermap.org/guide']")).ToBeVisibleAsync();
            var credits = (await credit.BoundingBoxAsync())!;
            var forecast = (await page.Locator(".forecast-column").BoundingBoxAsync())!;
            var sidebar = (await page.Locator(".sidebar").BoundingBoxAsync())!;
            var favorites = (await page.Locator("#favoritesPanel").BoundingBoxAsync())!;
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
            Assert.True(await credit.EvaluateAsync<bool>("el=>!!(el.previousElementSibling?.classList.contains('sidebar'))"));
            if (width <= 800)
            {
                Assert.True(sidebar.Y >= forecast.Y + forecast.Height);
                Assert.True(credits.Y >= sidebar.Y + sidebar.Height);
                Assert.True(credits.Y >= favorites.Y + favorites.Height);
                Assert.InRange(sidebar.Y - forecast.Y - forecast.Height, 0, 32);
            }
            else
            {
                Assert.True(sidebar.X >= forecast.X + forecast.Width);
                Assert.InRange(credits.Y - forecast.Y - forecast.Height, 0, 60);
                Assert.True(credits.X < sidebar.X);
            }
        }
    }
}
