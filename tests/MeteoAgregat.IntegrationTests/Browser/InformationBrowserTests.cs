using MeteoAgregat.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class InformationBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData(1920)]
    [InlineData(360)]
    public async Task UnifiedInformationIsAccessibleForModelForecastProbabilityAndSolar(int width)
    {
        await fixture.Reset(new DateTimeOffset(2026, 11, 19, 15, 10, 0, TimeSpan.Zero));
        fixture.Mode = "solar";
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, _) => errors.Add("JavaScript error");
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        Assert.DoesNotContain("джерела", await page.Locator("#quality").InnerTextAsync());
        Assert.DoesNotContain("Open-Meteo", await page.Locator("#slotTime").InnerTextAsync());
        Assert.DoesNotContain("Open-Meteo", await page.Locator("#precipitation").InnerTextAsync());
        Assert.DoesNotContain("Open-Meteo", await page.Locator("#solarDay").InnerTextAsync());
        var temperature = page.Locator("#temperatureSource")
            .GetByRole(AriaRole.Button, new()
            {
                Name = "Пояснення: Температура",
                Exact = true
            });
        await temperature.ClickAsync();
        var popup = page.Locator(".source-popover:popover-open");
        await Expect(popup).ToContainTextAsync("Розрахункова температура");
        await Expect(popup).Not.ToContainTextAsync("WeatherAPI.com");
        await temperature.PressAsync("Escape");
        await Expect(popup).ToHaveCountAsync(0);
        await page.Locator("#weatherDetails > summary").ClickAsync();
        Assert.Equal(0, await page.Locator("#metrics").GetByText("Погодні умови", new()
        {
            Exact = true
        }).CountAsync());
        var condition = page.Locator("#condition").GetByRole(AriaRole.Button);
        await condition.FocusAsync();
        await Expect(popup.GetByRole(AriaRole.Strong).First).ToHaveTextAsync("Погодні умови");
        await Expect(popup).ToContainTextAsync("погоди");
        await condition.PressAsync("Escape");
        var chance = page.Locator("#precipitation").GetByRole(AriaRole.Button);
        await chance.ClickAsync();
        await Expect(popup).ToContainTextAsync("16:00");
        await Expect(popup).ToContainTextAsync("17:00");
        await Expect(popup).ToContainTextAsync("0,1 мм");
        await chance.PressAsync("Escape");
        var solar = page.Locator("#solarDay").GetByRole(AriaRole.Button);
        await solar.PressAsync("Space");
        await Expect(popup).ToContainTextAsync("Розрахункові часи");
        var bounds = await popup.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.True(bounds.X >= 0 && bounds.Y >= 0 && bounds.X + bounds.Width <= width);
        await solar.PressAsync("Escape");
        await page.Locator("#timeline button:not(.past-slot)").First.ClickAsync();
        await page.Locator("#condition").GetByRole(AriaRole.Button).ClickAsync();
        await Expect(popup).ToContainTextAsync("погоди");
        await Expect(page.Locator("#sourceContent")).ToContainTextAsync("Powered by WeatherAPI.com");
        await Expect(page.Locator("#sourceContent a[href='https://creativecommons.org/licenses/by/4.0/']"))
            .ToBeVisibleAsync();
        Assert.Empty(errors);
    }

    [BrowserFact]
    public async Task GeocodingLinksKeepFocusAndEscapeRestoresTheTrigger()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Джерела пошуку",
            Exact = true
        })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        var credit = page.Locator(".geocoding-credit");
        await Expect(credit).ToBeVisibleAsync();
        await Expect(credit.GetByRole(AriaRole.Link, new()
        {
            Name = "GeoNames",
            Exact = true
        })).ToHaveAttributeAsync("href", "https://www.geonames.org/");
        await credit.GetByRole(AriaRole.Link).First.FocusAsync();
        await Expect(credit.GetByRole(AriaRole.Link).First).ToBeFocusedAsync();
        await page.GotoAsync("/terms.html");
        await Expect(page.Locator("main")).ToContainTextAsync("GeoNames");
        await Expect(page.Locator("p").Filter(new()
        {
            HasText = "Пошук населених пунктів"
        }).Locator("a[href='https://creativecommons.org/licenses/by/4.0/']")).ToBeVisibleAsync();
    }

    [BrowserFact]
    public async Task TouchCanOpenAndCloseInformationWithoutHorizontalOverflow()
    {
        await fixture.Reset();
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
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Джерела пошуку",
            Exact = true
        })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Combobox).FillAsync("Kyiv");
        await Expect(page.Locator(".geocoding-credit")).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
    }

    [BrowserFact]
    public async Task ConditionDisagreementExplainsItsChosenRepresentative()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/forecasts?*", async route =>
        {
            var response = await route.FetchAsync();
            var json = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            foreach (var point in json["points"]!.AsArray())
            {
                point!["conditionProvenance"]!["disagreement"] = true;
                point["conditionProvenance"]!["tie"] = true;
                point["conditionProvenance"]!["selectedProvider"] = "OpenWeather";
            }

            await route.FulfillAsync(new()
            {
                Response = response,
                Body = json.ToJsonString()
            });
        });
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#condition").GetByRole(AriaRole.Button).ClickAsync();
        var popup = page.Locator(".source-popover:popover-open");
        await Expect(popup).ToContainTextAsync("Загальний характер погоди");
        await Expect(popup).Not.ToContainTextAsync("OpenWeather");
        Assert.DoesNotContain("голос", await popup.InnerTextAsync());
    }

    [BrowserTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task UnicodeFeedbackMatchesRegisteredServerValidator(int scenario)
    {
        string[] samples =
        [
            "ІїЄєҐґ1!",
            "АаІі1234",
            "𐐀𐐨abcd1!",
            "Abcdef1̈",
            "Aa1!" + new string('x', 124),
            "Aa1!" + new string('x', 125),
        ];
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        var client = await page.EvaluateAsync<bool>(
            "async value=>{const {passwordChecks}=await import('/assets/react/client.js');const {csrf}=await import('/assets/react/client.js');return passwordChecks(value,(await csrf()).passwordPolicy).every(x=>x[2]);}",
            samples[scenario]
        );
        using var scope = fixture.App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var server = await scope
            .ServiceProvider.GetRequiredService<IPasswordValidator<ApplicationUser>>()
            .ValidateAsync(manager, new(), samples[scenario]);
        Assert.Equal(server.Succeeded, client);
    }

    [BrowserFact]
    public async Task RegistrationAcceptsUkrainianLettersWithAnActualSpecialCharacter()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        await page.Locator("#displayName").FillAsync("Тестова користувачка");
        await page.Locator("#email").FillAsync(Guid.NewGuid().ToString("N") + "@example.invalid");
        var value = "ІїЄєҐґ1!";
        await page.Locator("#password").FillAsync(value);
        await page.Locator("#confirmPassword").FillAsync(value);
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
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
    }

    [BrowserFact]
    public async Task UniqueUtf16AndMalformedSequencesAgreeAcrossRuntimeBoundaries()
    {
        await fixture.Reset(configure: services =>
            services.Configure<IdentityOptions>(o => o.Password.RequiredUniqueChars = 8)
        );
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(6);
        var client = await page.EvaluateAsync<bool[]>(
            """
            async()=>{const {passwordChecks}=await import('/assets/react/client.js');const {csrf}=await import('/assets/react/client.js');
            const policy=(await csrf()).passwordPolicy;
            return ['Аа1!Аа1!','ІїЄєҐґ1!','Аа1!abcd'+String.fromCharCode(0xd800)]
              .map(value=>passwordChecks(value,policy).every(x=>x[2]));}
            """
        );
        string[] values = ["Аа1!Аа1!", "ІїЄєҐґ1!", "Аа1!abcd" + (char)0xD800];
        using var scope = fixture.App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var validator = scope.ServiceProvider.GetRequiredService<IPasswordValidator<ApplicationUser>>();
        var server = new List<bool>();
        foreach (var value in values)
            server.Add((await validator.ValidateAsync(manager, new(), value)).Succeeded);
        Assert.Equal(server, client);
        Assert.Equal(new[] { false, true, false }, client);
    }
}
