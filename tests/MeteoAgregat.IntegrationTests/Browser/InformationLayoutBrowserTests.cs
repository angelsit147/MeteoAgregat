using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class InformationLayoutBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData(360)]
    [InlineData(390)]
    [InlineData(768)]
    [InlineData(1280)]
    [InlineData(1920)]
    public async Task ValueAndInformationStayTogetherAcrossWidthsAndTimeKinds(int width)
    {
        await fixture.Reset(new DateTimeOffset(2026, 11, 19, 15, 10, 0, TimeSpan.Zero));
        fixture.Mode = "solar";
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, _) => errors.Add("JavaScript error");
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await CheckValues(page, width);
        var wind = page.Locator("[data-metric=windSpeed] .metric-note");
        await Expect(wind).ToContainTextAsync("вітер");
        Assert.DoesNotContain("—", await page.Locator("#pointView").InnerTextAsync());
        await Expect(page.Locator("#quality")).ToBeHiddenAsync();
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("10°");
        var info = page.Locator("#temperatureSource button");
        await info.PressAsync("Enter");
        var popup = page.Locator(".source-popover:popover-open");
        await Expect(popup).ToContainTextAsync("Температура");
        await Expect(popup).Not.ToContainTextAsync("WeatherAPI.com");
        await info.PressAsync("Escape");
        await page.Locator("[data-unit=F]").ClickAsync();
        await Expect(page.Locator("#temperature")).ToHaveTextAsync("50°");
        await Expect(wind).ToContainTextAsync("вітер");
        await CheckValues(page, width);
        await page.Locator("[data-unit=C]").ClickAsync();
        if (width is 360 or 1280)
            await page.ScreenshotAsync(
                new()
                {
                    Path = BrowserFixture.ScreenshotPath($"info-layout-{width}.png"),
                    FullPage = true
                }
            );
        await page.Locator("#timeline button:not(.past-slot)").First.ClickAsync();
        await CheckValues(page, width);
        info = page.Locator("#temperatureSource button");
        await info.ClickAsync();
        await Expect(popup).Not.ToContainTextAsync("WeatherAPI.com");
        await info.PressAsync("Escape");
        Assert.Empty(errors);
    }

    [BrowserFact]
    public async Task TouchTargetsDoNotOverlapValuesOrUnitControls()
    {
        await fixture.Reset(new DateTimeOffset(2026, 11, 19, 15, 10, 0, TimeSpan.Zero));
        fixture.Mode = "solar";
        await using var context = await fixture.Browser.NewContextAsync(
            new()
            {
                BaseURL = fixture.BaseUrl,
                IgnoreHTTPSErrors = true,
                HasTouch = true,
                ViewportSize = new()
                {
                    Width = 360,
                    Height = 800
                },
            }
        );
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await CheckValues(page, 360);
        var info = page.Locator("#precipitation button");
        var box = await info.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box.Width >= 40 && box.Height >= 40);
        Assert.Equal("16px", await info.EvaluateAsync<string>("el=>getComputedStyle(el,'::before').width"));
        await info.TapAsync();
        var popup = page.Locator(".source-popover:popover-open");
        await Expect(popup).ToContainTextAsync("Імовірність");
        await Expect(popup).ToContainTextAsync("0,1 мм");
        box = await popup.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box.X >= 0 && box.X + box.Width <= 360);
        await info.TapAsync();
        await Expect(popup).ToHaveCountAsync(0);
    }

    [BrowserTheory]
    [InlineData("partial", "Неповні дані")]
    [InlineData("degraded", "Менше джерел")]
    [InlineData("lowerbound", "нижня межа")]
    public async Task WarningsAndUnavailableMetricReasonsRemainVisible(string mode, string expected)
    {
        await fixture.Reset();
        fixture.Mode = mode;
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        if (mode == "lowerbound")
        {
            await Expect(page.Locator("[data-metric=visibility] .metric-note")).ToContainTextAsync(expected);
            await Expect(page.Locator("[data-metric=visibility] .metric-value-row > strong")).ToHaveTextAsync("–");
        }
        else
            await Expect(page.Locator("#quality .tag").Filter(new()
            {
                HasText = expected
            })).ToBeVisibleAsync();
        await CheckValues(page, 360);
        Assert.Equal(0, await page.Locator("#quality .source-info").CountAsync());
    }

    private static async Task CheckValues(IPage page, int width)
    {
        await SameLine(page.Locator("#temperature"), page.Locator("#temperatureSource button"));
        await SameLine(page.Locator("#precipitation > strong"), page.Locator("#precipitation button"));
        await SameLine(page.Locator(".solar-value-row > span:first-child"), page.Locator("#solarDay button"));
        foreach (var row in await page.Locator(".metric-value-row").AllAsync())
            await SameLine(row.Locator(":scope > strong"), row.Locator("button"));
        var temperature = await page.Locator("#temperatureSource button").BoundingBoxAsync();
        Assert.NotNull(temperature);
        foreach (var unit in await page.Locator(".unit-switch button").AllAsync())
        {
            var box = await unit.BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(
                temperature.X + temperature.Width <= box.X
                    || box.X + box.Width <= temperature.X
                    || temperature.Y + temperature.Height <= box.Y
                    || box.Y + box.Height <= temperature.Y,
                "Information target overlaps a unit button"
            );
        }

        Assert.True(
            await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"),
            $"Page overflow at {width}px"
        );
        foreach (var button in await page.Locator("#pointView .source-info").AllAsync())
        {
            var box = await button.BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(box.X >= 0 && box.X + box.Width <= width, "Information target leaves viewport");
        }
    }

    private static async Task SameLine(ILocator value, ILocator button)
    {
        var text = await value.BoundingBoxAsync();
        var info = await button.BoundingBoxAsync();
        Assert.NotNull(text);
        Assert.NotNull(info);
        Assert.InRange(Math.Abs(text.Y + text.Height / 2 - info.Y - info.Height / 2), 0, 4);
        Assert.InRange(info.X - text.X - text.Width, 0, 12);
    }
}
