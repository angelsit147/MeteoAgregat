using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class RecoveryPrivacyBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserFact]
    public async Task EditedEmailDiscardsDelayedSuccessAndAllowsFreshRequest()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await page.RouteAsync("**/api/auth/forgot-password", async route =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                received.SetResult();
                await release.Task;
            }

            await route.FulfillAsync(
                new()
                {
                    Status = 202,
                    ContentType = "application/json",
                    Body = "{}",
                }
            );
        });
        await page.GotoAsync("/forgot-password.html");
        var email = page.Locator("#email");
        var submit = page.Locator("button[type=submit]");
        await email.FillAsync("one@example.invalid");
        await submit.ClickAsync();
        await received.Task;
        await email.FillAsync("two@example.invalid");
        release.SetResult();
        await Expect(submit).ToBeEnabledAsync();
        await Expect(page.Locator("#formMessage")).ToBeHiddenAsync();
        await submit.ClickAsync();
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Якщо акаунт існує");
        await email.FillAsync("");
        await Expect(page.Locator("#formMessage")).ToBeHiddenAsync();
        Assert.Equal(2, calls);
    }

    [BrowserFact]
    public async Task ResetUsesUnicodeRequirementsAndHighlightsServerRejectedLink()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/reset-password.html?email=fixture%40example.invalid&token=fixture");
        Assert.DoesNotContain("token=", page.Url);
        await page.Locator("#newPassword").FillAsync("Їжачок1!абв");
        await page.Locator("#confirmPassword").FillAsync("Їжачок1!абв");
        await Expect(page.Locator("#passwordRules li[data-met=false]")).ToHaveCountAsync(0);
        await Expect(page.Locator("#passwordMatch")).ToContainTextAsync("збігаються");
        await page.Locator("#newPassword").FillAsync("Їжачок1!абг");
        await Expect(page.Locator("#passwordMatch")).ToContainTextAsync("не збігаються");
        await page.Locator("#confirmPassword").FillAsync("Їжачок1!абг");
        await page.Locator("button[type=submit]").ClickAsync();
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("недійсне");
        await Expect(page.Locator("#authForm")).ToBeHiddenAsync();
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Запросіть нове посилання");
        await Expect(page.Locator("p.notice.warning a[href='/forgot-password.html']")).ToBeVisibleAsync();
    }

    [BrowserTheory]
    [InlineData(360)]
    [InlineData(390)]
    [InlineData(768)]
    [InlineData(1280)]
    public async Task PrivacyIsStaticAndMetricHelpHasNoProviderLists(int width)
    {
        await fixture.Reset();
        await using (
            var noScript = await fixture.Browser.NewContextAsync(
                new()
                {
                    BaseURL = fixture.BaseUrl,
                    IgnoreHTTPSErrors = true,
                    JavaScriptEnabled = false,
                    ViewportSize = new()
                    {
                        Width = width,
                        Height = 900
                    },
                }
            )
        )
        {
            var legal = await noScript.NewPageAsync();
            Assert.Equal(200, (await legal.GotoAsync("/privacy.html"))!.Status);
            await Expect(legal.GetByRole(AriaRole.Heading, new()
            {
                Name = "Політика приватності",
                Exact = true
            }))
                .ToBeVisibleAsync();
            Assert.True(await legal.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        }

        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        Assert.Equal(0, await page.GetByText("Що це означає?", new()
        {
            Exact = true
        }).CountAsync());
        foreach (var button in await page.Locator("#pointView .source-info").AllAsync())
        {
            await button.ClickAsync();
            var popup = page.Locator(".source-popover:popover-open");
            await Expect(popup).ToBeVisibleAsync();
            foreach (var name in new[] { "Open-Meteo", "OpenWeather", "MET Norway", "WeatherAPI" })
                await Expect(popup).Not.ToContainTextAsync(name);
            await button.PressAsync("Escape");
        }

        await Expect(page.Locator("#sources")).ToContainTextAsync("Використовувані сервіси");
        await Expect(page.Locator("#sources")).Not.ToContainTextAsync("Джерела поточного прогнозу");
        await Expect(page.Locator(".openweather-credit img")).ToBeVisibleAsync();
        Assert.Equal(
            "16px",
            await page.Locator("#temperatureSource button")
                .EvaluateAsync<string>("el=>getComputedStyle(el,'::before').width")
        );
        await Expect(page.Locator("#sources a[href='https://openweathermap.org/guide']")).ToBeVisibleAsync();
        await Expect(page.Locator("footer a[href='/privacy.html']")).ToBeVisibleAsync();
    }
}
