using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class ReactLayoutBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData(360)]
    [InlineData(390)]
    [InlineData(768)]
    [InlineData(1280)]
    public async Task LayoutPreservesWeatherFormsAndStaticTerms(int width)
    {
        await fixture.Reset(new DateTimeOffset(2026, 11, 19, 15, 10, 0, TimeSpan.Zero));
        fixture.Mode = "solar";
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, _) => errors.Add("JavaScript error");
        await page.AddInitScriptAsync(
            "document.addEventListener('securitypolicyviolation', e => { (window.violations ??= []).push(e.effectiveDirective); });"
        );
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Capture("weather");
        await page.Locator("#temperatureSource button").ClickAsync();
        await Expect(page.Locator(".source-popover:popover-open")).ToBeVisibleAsync();
        await Capture("popover");
        foreach (var route in new[] { "login", "register", "forgot-password", "reset-password", "profile", "terms" })
        {
            await page.GotoAsync('/' + route + ".html");
            await Expect(page.GetByRole(AriaRole.Heading, new()
            {
                Level = 1
            })).ToBeVisibleAsync();
            if (route == "register")
                await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
            await Capture(route);
        }

        Assert.Empty(errors);

        async Task Capture(string state)
        {
            Assert.True(
                await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"),
                $"Overflow: {state}/{width}"
            );
            Assert.Empty(await page.EvaluateAsync<string[]>("window.violations ?? []"));
            await Expect(page.Locator("header.site-header")).ToHaveCountAsync(1);
            await Expect(page.Locator("main#main")).ToHaveCountAsync(1);
            await Expect(page.Locator("footer.site-footer")).ToHaveCountAsync(1);
            var phase = Environment.GetEnvironmentVariable("METEO_LAYOUT_CAPTURE") ?? "after";
            Assert.Contains(phase, new[] { "before", "after" });
            var path = Path.Combine(
                Path.GetDirectoryName(BrowserFixture.ScreenshotPath("unused"))!,
                "react-ts-styles",
                phase
            );
            Directory.CreateDirectory(path);

            await page.Mouse.MoveAsync(0, 0);
            await page.EvaluateAsync("async () => { document.activeElement?.blur(); await document.fonts.ready; }");
            await page.ScreenshotAsync(
                new()
                {
                    Path = Path.Combine(path, $"{state}-{width}.png"),
                    FullPage = true,
                    Animations = ScreenshotAnimations.Disabled,
                }
            );
        }
    }
}
