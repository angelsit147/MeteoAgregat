using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class UsabilityBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private const string Password = "Browser!Fixture42";

    private static string Email() => Guid.NewGuid().ToString("N") + "@example.invalid";

    private static async Task FillRegistration(IPage page, string email)
    {
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        await page.Locator("#displayName").FillAsync("Перевірка UX");
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(Password);
        await page.Locator("#confirmPassword").FillAsync(Password);
    }

    private async Task<string> SignIn(IPage page)
    {
        var email = Email();
        await FillRegistration(page, email);
        await page.Locator("#acceptedTerms").CheckAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/login.html\\?registered=1"));
        await Login(page, email);
        return email;
    }

    private static async Task Login(IPage page, string email)
    {
        await page.GotoAsync("/login.html");
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Увійти",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
    }

    private static Task<JsonElement> Api(IPage page, string method, string path, object? body = null) =>
        page.EvaluateAsync<JsonElement>(
            """
            async ({method,path,body}) => { const {request}=await import('/assets/react/client.js');
              try { const value=await request(path,{method,access:path.startsWith('/api/favorites')?'private':'public',...(body?{body}:{})});return {ok:true,value}; }
              catch(e){return {ok:false,status:e.status,code:e.code};} }
            """,
            new
            {
                method,
                path,
                body,
            }
        );

    private static async Task<Guid> Resolve(IPage page, int id)
    {
        var r = await Api(
            page,
            "POST",
            "/api/locations/resolve",
            new
            {
                provider = "open-meteo",
                externalId = id.ToString()
            }
        );
        Assert.True(r.GetProperty("ok").GetBoolean());
        return r.GetProperty("value").GetProperty("locationId").GetGuid();
    }

    private static Task Save(IPage page, Guid id, bool saved) =>
        page.EvaluateAsync(
            "async ({id,saved})=>{const {setFavorite}=await import('/assets/react/client.js');await setFavorite(id,saved);}",
            new
            {
                id,
                saved
            }
        );

    [BrowserFact]
    public async Task PasswordFeedbackIsNeutralLiveReversibleAndAccessible()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li[data-met=false]")).ToHaveCountAsync(5);
        await Expect(page.Locator("#passwordMatch")).ToBeHiddenAsync();
        await page.Locator("#password").FocusAsync();
        await page.Keyboard.TypeAsync("a");
        await Expect(page.Locator("li[data-rule=lowercase]")).ToHaveAttributeAsync("data-met", "true");
        await page.Keyboard.TypeAsync("A1!");
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(4);
        await page.Keyboard.TypeAsync("abcd");
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
        await page.Locator("#confirmPassword").FillAsync("aA1!abcd");
        await Expect(page.Locator("#passwordMatch")).ToContainTextAsync("Паролі збігаються");
        await page.Locator("#password").PressAsync("End");
        await page.Locator("#password").PressAsync("Backspace");
        await Expect(page.Locator("li[data-rule=length]")).ToHaveAttributeAsync("data-met", "false");
        await Expect(page.Locator("#passwordMatch")).ToHaveTextAsync("Паролі не збігаються");
        await page.Locator("#password").FillAsync(Password);
        await page.Locator("#confirmPassword").FillAsync(Password);
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
        await page.Locator("#password").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(page.Locator("[data-password=password]")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator("#password")).ToHaveAttributeAsync("type", "text");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator("#password")).ToHaveAttributeAsync("type", "password");
        await Expect(page.Locator("#password")).ToHaveAttributeAsync("aria-describedby", new Regex("passwordRules"));
        await Expect(page.Locator("#passwordProgress")).ToHaveAttributeAsync("role", "status");
        await page.Locator("#password").FillAsync("");
        await Expect(page.Locator("#passwordRules li[data-met=false]")).ToHaveCountAsync(5);
    }

    [BrowserFact]
    public async Task PasswordManagerValuesWithoutInputEventsAreDetectedLocally()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        await page.EvaluateAsync(
            "value=>{document.querySelector('#password').value=value;document.querySelector('#confirmPassword').value=value;}",
            Password
        );
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
        await Expect(page.Locator("#passwordMatch")).ToContainTextAsync("Паролі збігаються");
        Assert.False(
            await page.EvaluateAsync<bool>(
                "value=>JSON.stringify({...localStorage,...sessionStorage}).includes(value)",
                Password
            )
        );
    }

    [BrowserFact]
    public async Task ClipboardPasteAndCustomizedServerPolicyUpdateTheSameHints()
    {
        await fixture.Reset(configure: services =>
            services.Configure<IdentityOptions>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Password.RequiredUniqueChars = 4;
                o.Password.RequireNonAlphanumeric = false;
            })
        );
        await using var context = await fixture.Context();
        await context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        await Expect(page.Locator("li[data-rule=symbol]")).ToHaveCountAsync(0);
        await Expect(page.Locator("#password")).ToHaveAttributeAsync("minlength", "12");
        await page.EvaluateAsync("value=>navigator.clipboard.writeText(value)", "Abcdefghijk1");
        await page.Locator("#password").FocusAsync();
        await page.Keyboard.PressAsync("Control+V");
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
        await page.Locator("#password").FillAsync("Aa1Aa1Aa1Aa1");
        await Expect(page.Locator("li[data-rule=unique]")).ToHaveAttributeAsync("data-met", "false");
        var max = await page.EvaluateAsync<bool>(
            "async()=>{const {passwordChecks}=await import('/assets/react/client.js');const {csrf}=await import('/assets/react/client.js');return passwordChecks('Ab1!'+ 'a'.repeat(125),(await csrf()).passwordPolicy).some(x=>!x[2]);}"
        );
        Assert.True(max);
        await page.EvaluateAsync("()=>navigator.clipboard.writeText('')");
    }

    [BrowserTheory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task ClientChecksAgreeWithActualIdentityValidator(int scenario)
    {
        string[] samples =
        [
            "abcdefgh",
            "Abcdefgh",
            "Abcdefg1",
            "Abcdef1!",
            "Abcdef1 ",
            "Абвгде1!",
            "Abcdef1ї",
            "Abcdef1😀",
            "",
            "short",
        ];
        var password = samples[scenario];
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/register.html");
        await Expect(page.Locator("#passwordRules li")).ToHaveCountAsync(5);
        var client = await page.EvaluateAsync<bool>(
            "async value=>{const {passwordChecks}=await import('/assets/react/client.js');const {csrf}=await import('/assets/react/client.js');return passwordChecks(value,(await csrf()).passwordPolicy).every(x=>x[2]);}",
            password
        );
        using var scope = fixture.App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await scope
            .ServiceProvider.GetRequiredService<IPasswordValidator<ApplicationUser>>()
            .ValidateAsync(manager, new ApplicationUser(), password);
        Assert.Equal(
            result.Succeeded
                && password.Length is >= AccountValidation.MinPasswordLength and <= AccountValidation.MaxPasswordLength,
            client
        );
    }

    [BrowserFact]
    public async Task InvalidSubmitIsBlockedButServerErrorsStillAppearAfterValidFeedback()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var sent = 0;
        page.Request += (_, r) =>
        {
            if (r.Method == "POST" && r.Url.EndsWith("/api/auth/register", StringComparison.Ordinal))
                sent++;
        };
        await FillRegistration(page, Email());
        await page.Locator("#acceptedTerms").CheckAsync();
        await page.Locator("#password").FillAsync("weakpass");
        await page.Locator("#confirmPassword").FillAsync("weakpass");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#password-error")).Not.ToBeEmptyAsync();
        Assert.Equal(0, sent);
        await page.RouteAsync("**/api/auth/register", r =>
            r.FulfillAsync(
                new()
                {
                    Status = 400,
                    ContentType = "application/problem+json",
                    Body = "{\"code\":\"account_validation_failed\",\"title\":\"Сервер відхилив реєстрацію.\"}",
                }
            )
        );
        await page.Locator("#password").FillAsync(Password);
        await page.Locator("#confirmPassword").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#formMessage")).ToBeVisibleAsync();
        await Expect(page.Locator("#password")).ToHaveValueAsync("");
        Assert.Equal(1, sent);
    }

    [BrowserFact]
    public async Task TermsCanBeReadBeforeConsentAndConsentIsRequiredForSuccessfulRegistration()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await FillRegistration(page, Email());
        var link = page.Locator("#authForm a[href='/terms.html']");
        Assert.Equal("_blank", await link.GetAttributeAsync("target"));
        var terms = await page.RunAndWaitForPopupAsync(() => link.ClickAsync());
        await Expect(terms.Locator("main")).ToContainTextAsync("до п’яти");
        await Expect(terms.Locator("main")).Not.ToContainTextAsync("min/max");
        await terms.CloseAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#acceptedTerms-error")).Not.ToBeEmptyAsync();
        await page.Locator("#acceptedTerms").CheckAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/login.html\\?registered=1"));
    }

    [BrowserFact]
    public async Task FiveFavoritesSynchronizeTabsKeepUnsavedProfileAndFreePlaceAfterDelete()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = await SignIn(page);
        var ids = new List<Guid>();
        for (var i = 10; i < 16; i++)
            ids.Add(await Resolve(page, i));
        for (var i = 0; i < 4; i++)
            await Save(page, ids[i], true);
        var other = await context.NewPageAsync();
        await other.GotoAsync("/profile.html");
        await Expect(other.Locator("#profileFavoritesHeading")).ToHaveTextAsync("Обрані міста: 4 із 5");
        await other.Locator("#displayName").FillAsync("Незбережена чернетка");
        await Save(page, ids[4], true);
        await Expect(other.Locator("#profileFavoritesHeading")).ToHaveTextAsync("Обрані міста: 5 із 5");
        await Expect(other.Locator("#displayName")).ToHaveValueAsync("Незбережена чернетка");
        var sixth = await Api(page, "PUT", "/api/favorites/" + ids[5]);
        Assert.Equal("favorite_limit_reached", sixth.GetProperty("code").GetString());
        await page.GotoAsync("/?locationId=" + ids[5]);
        await Expect(page.Locator("#favoriteButton")).ToBeDisabledAsync();
        await Expect(page.Locator("#favoriteLimitNote")).ToContainTextAsync("до 5");
        await other.GetByRole(AriaRole.Button, new()
        {
            Name = "Видалити Місто 10 з обраного"
        }).ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToBeEnabledAsync();
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(other.Locator("#profileFavoritesHeading")).ToHaveTextAsync("Обрані міста: 5 із 5");
        await page.ReloadAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GotoAsync("/profile.html");
        await page.Locator("#logout").ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/");
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(5);
    }

    [BrowserFact]
    public async Task LegacySevenRemainVisibleAndNoItemsAreSilentlyRemoved()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = await SignIn(page);
        var ids = new List<Guid>();
        for (var i = 20; i < 28; i++)
            ids.Add(await Resolve(page, i));
        await using (var db = fixture.Sql.CreateContext())
        {
            var owner = (await db.Users.SingleAsync(x => x.Email == email)).Id;
            db.FavoriteLocations.AddRange(
                ids.Take(7)
                    .Select(c => new FavoriteLocation
                    {
                        UserId = owner,
                        LocationId = c,
                        CreatedAtUtc = fixture.Clock.GetUtcNow(),
                    })
            );
            await db.SaveChangesAsync();
        }

        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(7);
        await Expect(page.Locator("#profileFavoritesHeading")).ToHaveTextAsync("Обрані міста: 7 (ліміт 5)");
        Assert.Equal(
            "favorite_limit_reached",
            (await Api(page, "PUT", "/api/favorites/" + ids[7])).GetProperty("code").GetString()
        );
        for (var i = 0; i < 3; i++)
        {
            await page.Locator("#profileFavorites button").First.ClickAsync();
            await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(6 - i);
        }

        await Save(page, ids[7], true);
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(5);
    }

    [BrowserFact]
    public async Task StaleTabGetsTypedLimitAndRefreshesInsteadOfClaimingSuccessfulAdd()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await SignIn(page);
        var ids = new List<Guid>();
        for (var i = 30; i < 36; i++)
            ids.Add(await Resolve(page, i));
        foreach (var id in ids.Take(4))
            await Save(page, id, true);
        await page.GotoAsync("/?locationId=" + ids[5]);
        await Expect(page.Locator("#favoriteButton")).ToBeEnabledAsync();

        Assert.True((await Api(page, "PUT", "/api/favorites/" + ids[4])).GetProperty("ok").GetBoolean());
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(page.Locator("#favoriteButton")).ToBeDisabledAsync();
        await Expect(page.Locator("#favoritesHeading")).ToHaveTextAsync("Обрані міста: 5 із 5");
        await Expect(page.Locator("#favoriteLimitNote")).ToContainTextAsync("Видаліть одне");
    }

    [BrowserFact]
    public async Task OriginalUkrainianSearchUsesRealClientFallbackAndKeyboardSelection()
    {
        using var handler = new GeocodingTestHandler(
            (r, _) =>
            {
                Microsoft
                    .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(r.RequestUri!.Query)
                    .TryGetValue("name", out var q);
                var city = GeocodingTestHandler.City.Replace("Київ", "Stanyshivka").Replace("703448", "692945");
                return Task.FromResult(
                    GeocodingTestHandler.Json(
                        r.RequestUri.AbsolutePath.EndsWith("/get", StringComparison.Ordinal) ? city
                        : q == "Станишівка" ? "{}"
                        : "{\"results\":[" + city + "]}"
                    )
                );
            }
        );
        await fixture.Reset(configure: handler.Configure);
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("Станишівка");
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        await Expect(page.GetByRole(AriaRole.Option)).ToContainTextAsync("Stanyshivka");
        Assert.Equal(2, handler.Calls);
        await input.PressAsync("ArrowDown");
        await input.PressAsync("ArrowUp");
        await input.PressAsync("Enter");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Stanyshivka");
        await input.FillAsync("");
        await Expect(page.GetByRole(AriaRole.Option)).ToHaveCountAsync(0);
    }

    [BrowserTheory]
    [InlineData(1920)]
    [InlineData(768)]
    [InlineData(360)]
    public async Task PasswordRulesRemainCompactAtSupportedWidths(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await FillRegistration(page, Email());
        await Expect(page.Locator("#passwordRules li[data-met=true]")).ToHaveCountAsync(5);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath("password-rules-" + width + ".png"),
                FullPage = true
            }
        );
    }
}
