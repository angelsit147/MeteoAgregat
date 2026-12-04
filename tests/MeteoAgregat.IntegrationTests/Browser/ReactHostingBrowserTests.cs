using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class ReactHostingBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserFact]
    public async Task InvalidDirectLocationOffersSearchAndDoesNotOpenHistory()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.GotoAsync("/?locationId=not-a-location");
        await Expect(page.Locator("#weatherState")).ToContainTextAsync("Некоректне посилання");
        await Expect(page.Locator("#forecast")).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Знайти місто",
            Exact = true
        }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Combobox)).ToBeFocusedAsync();
        await GuestBrowserTests.SearchKyiv(page);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task EveryPageOpensDirectlyAndReloadsWithTheProductionPolicy()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(390);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, _) => errors.Add("JavaScript");
        await page.AddInitScriptAsync(
            """
            document.addEventListener('securitypolicyviolation', event => {
                (window.violations ??= []).push(event.effectiveDirective);
            });
            """
        );
        foreach (
            var route in new[]
            {
                "/",
                "/login.html",
                "/register.html",
                "/forgot-password.html",
                "/reset-password.html",
                "/profile.html",
                "/terms.html",
            }
        )
        {
            Assert.Equal(200, (await page.GotoAsync(route))!.Status);
            var response = (await page.ReloadAsync())!;
            Assert.Equal(200, response.Status);
            var policy = await response.HeaderValueAsync("Content-Security-Policy");
            Assert.NotNull(policy);
            Assert.Contains("script-src 'self'", policy);
            Assert.Contains("style-src 'self'", policy);
            Assert.DoesNotContain("unsafe-inline", policy);
            Assert.DoesNotContain("unsafe-eval", policy);
            await Expect(page.GetByRole(AriaRole.Heading, new()
            {
                Level = 1
            })).ToBeVisibleAsync();
            if (route == "/")
                await Expect(page.GetByRole(AriaRole.Combobox)).ToBeVisibleAsync();
            if (route == "/reset-password.html")
                await Expect(page.Locator("#formMessage")).ToContainTextAsync("недійсне");
            if (route == "/profile.html")
                await Expect(page.Locator("#profileMessage")).ToContainTextAsync("увійдіть");
            Assert.Empty(await page.EvaluateAsync<string[]>("window.violations ?? []"));
            Assert.Equal(0, await page.Locator("style").CountAsync());
            var stylesheet = await page.APIRequest.GetAsync("/assets/react/client.css");
            Assert.Equal(200, stylesheet.Status);
            Assert.Contains("text/css", stylesheet.Headers["content-type"]);
            Assert.Contains(".source-info", await stylesheet.TextAsync());
        }

        Assert.Empty(errors);
    }

    [BrowserFact]
    public async Task ServiceTermsAndAttributionsAreReadableBeforeJavaScriptRuns()
    {
        await fixture.Reset();
        await using var context = await fixture.Browser.NewContextAsync(
            new()
            {
                BaseURL = fixture.BaseUrl,
                IgnoreHTTPSErrors = true,
                JavaScriptEnabled = false,
            }
        );
        var page = await context.NewPageAsync();
        Assert.Equal(200, (await page.GotoAsync("/terms.html#weather-sources"))!.Status);
        await Expect(page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Про сервіс та умови використання"
        }))
            .ToBeVisibleAsync();
        await Expect(page.Locator("#weather-sources")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new()
        {
            Name = "GeoNames"
        }))
            .ToHaveAttributeAsync("href", "https://www.geonames.org/");
    }
}
