using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class AccountBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserFact]
    public async Task SettingsSynchronizeAcrossTabsWithoutReplacingProfileDraft()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await GuestBrowserTests.SearchKyiv(page);
        var profile = await context.NewPageAsync();
        await profile.GotoAsync("/profile.html");
        await Expect(profile.Locator("#privateContent")).ToBeVisibleAsync();
        await profile.Locator("#temperatureUnit").SelectOptionAsync("F");
        await profile.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(profile.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await Expect(page.Locator("[data-unit=F]")).ToHaveAttributeAsync("aria-pressed", "true");
        var draft = await context.NewPageAsync();
        await draft.GotoAsync("/profile.html");
        await draft.Locator("#displayName").FillAsync("Чернетка користувачки");
        await profile.Locator("#temperatureUnit").SelectOptionAsync("C");
        await profile.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(page.Locator("[data-unit=C]")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(draft.Locator("#displayName")).ToHaveValueAsync("Чернетка користувачки");
        await draft.Locator("#nameForm button[type=submit]").ClickAsync();
        await Expect(draft.Locator("#nameMessage")).ToContainTextAsync("іншій сесії");
        await Expect(draft.Locator("#displayName")).ToHaveValueAsync("Чернетка користувачки");
    }

    private const string Password = "Browser!Fixture42";
    private const string Updated = "Updated!Fixture43";

    private static string Email() => Guid.NewGuid().ToString("N") + "@example.invalid";

    private static async Task Register(IPage page, string email)
    {
        await page.GotoAsync("/register.html");
        await page.GetByLabel("Ваше ім’я", new()
        {
            Exact = true
        }).FillAsync("Тестова користувачка");
        await page.GetByLabel("Електронна пошта", new()
        {
            Exact = true
        }).FillAsync(email);
        await page.Locator("#password").FillAsync(Password);
        await page.Locator("#confirmPassword").FillAsync(Password);
        await page.Locator("#acceptedTerms").CheckAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/login.html\\?registered=1"));
    }

    private static async Task FillLogin(IPage page, string email, string password = Password)
    {
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Увійти",
            Exact = true
        }).ClickAsync();
    }

    [BrowserFact]
    public async Task LoginPrefersDefaultOverOldReturnButDirectForecastStillWins()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var kyiv = new Uri(page.Url).PathAndQuery;
        await page.ReloadAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        var email = Email();
        await Register(page, email);
        await FillLogin(page, email);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.GotoAsync("/profile.html");
        await page.Locator("#defaultSearch input").FillAsync("Житомир");
        await page.Locator("#defaultSearch").GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Житомир");
        await page.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await page.Locator("#logout").ClickAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await Login(page, email, returnUrl: kyiv);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Житомир");
        await page.GotoAsync(kyiv);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.ReloadAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.GotoAsync("/");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Житомир");
    }

    [BrowserFact]
    public async Task ProfileChangesUnicodePasswordAndSignsOutOtherTabs()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await page.Locator("#rememberMe").CheckAsync();
        await FillLogin(page, email);
        await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
        var cookie = Assert.Single(await context.CookiesAsync(), c => c.Name == "__Host-MeteoAgregat.Auth");
        Assert.True(cookie.Expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && cookie.Secure && cookie.HttpOnly);
        await using var reopened = await fixture.Context();
        await reopened.AddCookiesAsync([
            new Cookie
            {
                Name = cookie.Name,
                Value = cookie.Value,
                Domain = cookie.Domain,
                Path = cookie.Path,
                Expires = cookie.Expires,
                Secure = cookie.Secure,
                HttpOnly = cookie.HttpOnly,
                SameSite = cookie.SameSite,
            },
        ]);
        var reopenedPage = await reopened.NewPageAsync();
        await reopenedPage.GotoAsync("/profile.html");
        await Expect(reopenedPage.Locator("#privateContent")).ToBeVisibleAsync();
        var other = await context.NewPageAsync();
        await other.GotoAsync("/profile.html");
        await Expect(other.Locator("#privateContent")).ToBeVisibleAsync();
        await page.GotoAsync("/profile.html");
        await page.Locator("#toggleChangePassword").ClickAsync();
        var change = page.Locator("#changePasswordForm");
        const string next = "ІїЄєҐґ1!";
        await change.Locator("[name=currentPassword]").FillAsync(Password);
        await change.Locator("[name=newPassword]").FillAsync(next);
        await change.Locator("[name=confirmPassword]").FillAsync(next);
        await Expect(change.Locator("[data-met=true]")).ToHaveCountAsync(5);
        await change.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти новий пароль"
        }).ClickAsync();
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Пароль змінено");
        await Expect(other.Locator("#privateContent")).ToBeHiddenAsync();
        await Login(page, email, next);
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserRestartRestoresOnlyRememberedSession(bool remembered)
    {
        await fixture.Reset(DateTimeOffset.UtcNow);
        var profile = Directory.CreateTempSubdirectory("meteo-browser-session-");
        try
        {
            await using (var first = await fixture.PersistentContext(profile.FullName))
            {
                var page = first.Pages.Single();
                var email = Email();
                await Register(page, email);
                if (remembered)
                    await page.Locator("#rememberMe").CheckAsync();
                await FillLogin(page, email);
                await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
            }

            await using (var reopened = await fixture.PersistentContext(profile.FullName))
            {
                var page = reopened.Pages.Single();
                await page.GotoAsync("/profile.html");
                if (remembered)
                    await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
                else
                    await Expect(page.Locator("#profileMessage")).ToContainTextAsync("увійдіть");
            }
        }
        finally
        {
            profile.Delete(recursive: true);
        }
    }

    private static async Task Login(IPage page, string email, string password = Password, string returnUrl = "/")
    {
        await page.GotoAsync("/login.html?returnUrl=" + Uri.EscapeDataString(returnUrl));
        await FillLogin(page, email, password);
        await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
    }

    private static async Task<IBrowserContext> CopyCookies(BrowserFixture fixture, IBrowserContext original)
    {
        var clone = await fixture.Context();
        await clone.AddCookiesAsync(
            (await original.CookiesAsync()).Select(x => new Cookie
            {
                Name = x.Name,
                Value = x.Value,
                Domain = x.Domain,
                Path = x.Path,
                Expires = x.Expires,
                HttpOnly = x.HttpOnly,
                Secure = x.Secure,
                SameSite = x.SameSite,
            })
        );
        return clone;
    }

    private static async Task ResetPage(IPage page, Uri link)
    {
        try
        {
            await page.GotoAsync(link.AbsoluteUri);
        }
        catch (PlaywrightException)
        {
            throw new InvalidOperationException("Reset page navigation failed; sensitive URL omitted.");
        }

        Assert.True(new Uri(page.Url).Query.Length == 0, "Reset query must be removed without logging its values.");
    }

    private static async Task FillReset(IPage page)
    {
        await page.Locator("#newPassword").FillAsync(Updated);
        await page.Locator("#confirmPassword").FillAsync(Updated);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти новий пароль",
            Exact = true
        }).ClickAsync();
    }

    [BrowserFact]
    public async Task AuthLifecycleValidationTermsDuplicateLoginAndSafeReturn()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await page.GotoAsync("/register.html");
        await page.Locator("#displayName").FillAsync("Тест");
        await page.Locator("#email").FillAsync("not-an-email");
        await page.Locator("#password").FillAsync("short");
        await page.Locator("#confirmPassword").FillAsync("different");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#acceptedTerms-error")).ToContainTextAsync("згоду");
        await Expect(page.Locator("#email-error")).ToContainTextAsync("коректну");
        await page.GotoAsync("/terms.html");
        await Expect(page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Про сервіс та умови використання"
        }))
            .ToBeVisibleAsync();
        await Register(page, email);
        Assert.Equal(401, (await context.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        await FillLogin(page, email, "Incorrect!Password42");
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Неправильний логін або пароль");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Показати пароль",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#password")).ToHaveAttributeAsync("type", "text");
        await Login(page, email, returnUrl: "//example.invalid/steal");
        Assert.Equal("localhost", new Uri(page.Url).Host);
        Assert.Equal("/", new Uri(page.Url).AbsolutePath);
        await page.GotoAsync("/register.html");
        await page.Locator("#displayName").FillAsync("Дублікат");
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(Password);
        await page.Locator("#confirmPassword").FillAsync(Password);
        await page.Locator("#acceptedTerms").CheckAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Створити акаунт",
            Exact = true
        }).ClickAsync();
        await Expect(page.Locator("#email-error")).ToContainTextAsync("зареєстрована");
    }

    [BrowserFact]
    public async Task ProfileAndFavoritesPersistDefaultAndUnitsAcrossLogin()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await page.Locator("#displayName").FillAsync("Оновлене ім’я");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти ім’я"
        }).ClickAsync();
        await Expect(page.Locator("#nameMessage")).ToContainTextAsync("Ім’я збережено");
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await page.Locator("#defaultSearch input").FillAsync("Kyiv");
        await page.Locator("#defaultSearch").GetByRole(AriaRole.Option).ClickAsync();
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти налаштування"
        }).ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await page.GotoAsync("/");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await Expect(page.Locator("[data-unit=F]")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator("#nearestNow")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator("#timeline .time-slot")).ToHaveCountAsync(8);
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Видалити Київ з обраного"
        }).ClickAsync();
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(0);
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        await page.ReloadAsync();
        await Expect(page.Locator("#displayName")).ToHaveValueAsync("Оновлене ім’я");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        await page.Locator("#clearDefault").ClickAsync();
        await Expect(page.Locator("#currentDefault")).ToHaveTextAsync("Місто не вибрано");
        await page.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await page.Locator("#logout").ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/");
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#displayName")).ToHaveValueAsync("Оновлене ім’я");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        await Expect(page.Locator("#currentDefault")).ToHaveTextAsync("Місто не вибрано");
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath("profile-1920.png"),
            FullPage = true
        });
    }

    [BrowserFact]
    public async Task ProfileConflictAndWriteFailureNeverClaimSuccess()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        var other = await context.NewPageAsync();
        await other.GotoAsync("/profile.html");
        await Expect(other.Locator("#privateContent")).ToBeVisibleAsync();
        await other.Locator("#displayName").FillAsync("Друга зміна");
        await page.Locator("#displayName").FillAsync("Перша зміна");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти ім’я"
        }).ClickAsync();
        await Expect(page.Locator("#nameMessage")).ToContainTextAsync("збережено");
        await other.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти ім’я"
        }).ClickAsync();
        await Expect(other.Locator("#nameMessage")).ToContainTextAsync("іншій сесії");
        await Expect(other.Locator("#displayName")).ToHaveValueAsync("Друга зміна");
        await other.Locator("#reloadProfile").ClickAsync();
        await Expect(other.Locator("#displayName")).ToHaveValueAsync("Перша зміна");
        await other.RouteAsync("**/api/profile", async route =>
        {
            if (route.Request.Method == "PUT")
                await route.FulfillAsync(
                    new()
                    {
                        Status = 503,
                        ContentType = "application/problem+json",
                        Body = "{\"code\":\"account_storage_unavailable\",\"title\":\"Недоступно\"}",
                    }
                );
            else
                await route.ContinueAsync();
        });
        await other.Locator("#displayName").FillAsync("Не збережено");
        await other.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти ім’я"
        }).ClickAsync();
        await Expect(other.Locator("#nameMessage")).ToContainTextAsync("недоступний");
        await page.ReloadAsync();
        await Expect(page.Locator("#displayName")).ToHaveValueAsync("Перша зміна");
    }

    [BrowserFact]
    public async Task GuestFavoriteReturnsSafelyToTheSelectedForecast()
    {
        await fixture.Reset();
        await using var registered = await fixture.Context();
        var setup = await registered.NewPageAsync();
        var email = Email();
        await Register(setup, email);
        await using var guest = await fixture.Context();
        var page = await guest.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#authForm")).ToBeVisibleAsync();
        await Expect(page.Locator(".auth-card>.muted")).ToContainTextAsync("обраних");
        await FillLogin(page, email);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await Expect(page.Locator("#authLink")).ToContainTextAsync("Мій профіль");
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [BrowserFact]
    public async Task BrowserResetRevokesTwoSessionsAndAllowsOnlyNewPassword()
    {
        await fixture.Reset();
        await using var first = await fixture.Context();
        var page = await first.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await using var second = await fixture.Context();
        var secondPage = await second.NewPageAsync();
        await Login(secondPage, email);
        await using var replay = await CopyCookies(fixture, first);
        await page.GotoAsync("/forgot-password.html");
        await page.Locator("#email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Запитати інструкцію"
        }).ClickAsync();
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Якщо акаунт існує");
        var link = await fixture.Mail.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(fixture.BaseUrl, link.GetLeftPart(UriPartial.Authority));
        await using var reset = await fixture.Context();
        var resetPage = await reset.NewPageAsync();
        await ResetPage(resetPage, link);
        await FillReset(resetPage);
        await Expect(resetPage.Locator("#formMessage")).ToContainTextAsync("Пароль змінено");
        Assert.Equal(401, (await first.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        Assert.Equal(401, (await second.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        Assert.Equal(401, (await replay.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        await ResetPage(resetPage, link);
        await FillReset(resetPage);
        await Expect(resetPage.Locator("#formMessage")).ToContainTextAsync("недійсне");
        await resetPage.GotoAsync("/login.html");
        await FillLogin(resetPage, email);
        await Expect(resetPage.Locator("#formMessage")).ToContainTextAsync("Неправильний");
        await Login(resetPage, email, Updated);
        Assert.True(
            await resetPage.EvaluateAsync<bool>(
                "!Object.keys(localStorage).some(k=>/token|password|profile|session/i.test(k))"
            )
        );
    }

    [BrowserTheory]
    [InlineData("expired")]
    [InlineData("modified")]
    public async Task BrowserResetRejectsExpiredOrModifiedTokenWithoutLeakingQuery(string mode)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await page.GotoAsync("/forgot-password.html");
        await page.Locator("#email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Запитати інструкцію"
        }).ClickAsync();
        var link = await fixture.Mail.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (mode == "expired")
            fixture.Clock.Advance(TimeSpan.FromMinutes(30));
        else
            link = new(link.AbsoluteUri + "A");
        await ResetPage(page, link);
        await FillReset(page);
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("недійсне");
        var response = await context.APIRequest.GetAsync(fixture.BaseUrl + "/reset-password.html");
        Assert.Equal(200, response.Status);
        Assert.Equal("no-referrer", response.Headers["referrer-policy"]);
        Assert.Contains("no-store", response.Headers["cache-control"]);
    }

    [BrowserFact]
    public async Task SessionAndOwnershipIdleExpiryAndActivityThrottle()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
        var activity = 0;
        page.Request += (_, r) =>
        {
            if (r.Url.EndsWith("/api/auth/activity", StringComparison.Ordinal))
                Interlocked.Increment(ref activity);
        };
        for (var i = 0; i < 5; i++)
            await page.Locator("#displayName").ClickAsync();
        await page.WaitForTimeoutAsync(100);
        Assert.Equal(1, activity);
        fixture.Clock.Advance(TimeSpan.FromMinutes(31));
        await page.Locator("#displayName").FillAsync("Прострочена зміна");
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Зберегти ім’я"
        }).ClickAsync();
        await Expect(page.Locator("#privateContent")).ToBeHiddenAsync();
        await Expect(page.Locator("#privateContent input")).ToHaveCountAsync(0);
        await Expect(page.Locator("#sessionNotice")).ToContainTextAsync("Сесію завершено");
    }

    [BrowserFact]
    public async Task OfflineLogoutBlocksPrivateDataAcrossReloadUntilRetry()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
        await context.SetOfflineAsync(true);
        await page.Locator("#logout").ClickAsync();
        await Expect(page.Locator("#privateContent")).ToBeHiddenAsync();
        await Expect(page.Locator("#sessionNotice")).ToContainTextAsync("ще не завершено");
        await context.SetOfflineAsync(false);
        await page.ReloadAsync();
        await Expect(page.Locator("#privateContent")).ToBeHiddenAsync();
        Assert.Equal(200, (await context.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Повторити вихід",
            Exact = true
        }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/");
        Assert.Equal(401, (await context.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
    }

    [BrowserFact]
    public async Task TwoUsersNeverSeeEachOthersProfileOrFavorites()
    {
        await fixture.Reset();
        await using var first = await fixture.Context();
        var a = await first.NewPageAsync();
        var emailA = Email();
        await Register(a, emailA);
        await Login(a, emailA);
        await GuestBrowserTests.SearchKyiv(a);
        await a.Locator("#favoriteButton").ClickAsync();
        await using var second = await fixture.Context();
        var b = await second.NewPageAsync();
        var emailB = Email();
        await Register(b, emailB);
        await Login(b, emailB);
        await b.GotoAsync("/profile.html");
        await Expect(b.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(0);
        await Expect(b.Locator("#profileEmail")).ToHaveTextAsync(emailB);
        await a.GotoAsync("/profile.html");
        await Expect(a.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(1);
        await Expect(a.Locator("#profileEmail")).ToHaveTextAsync(emailA);
    }

    [BrowserFact]
    public async Task DeleteDialogCancelWrongPasswordAndConfirmedDeleteRevokeCookie()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await GuestBrowserTests.SearchKyiv(page);
        await using var replay = await CopyCookies(fixture, context);
        await page.GotoAsync("/profile.html");
        await page.Locator("#openDelete").ClickAsync();
        await Expect(page.Locator("#currentPassword")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#deleteDialog")).ToBeHiddenAsync();
        await Expect(page.Locator("#openDelete")).ToBeFocusedAsync();
        Assert.Equal(200, (await context.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        await page.Locator("#openDelete").ClickAsync();
        await page.Locator("#currentPassword").FillAsync("Incorrect!Password42");
        await page.Locator("#deleteConfirmed").CheckAsync();
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Підтвердити видалення"
        }).ClickAsync();
        await Expect(page.Locator("#deleteMessage")).ToContainTextAsync("Неправильний");
        await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
        await page.Locator("#currentPassword").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new()
        {
            Name = "Підтвердити видалення"
        }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/");
        Assert.Equal(401, (await replay.APIRequest.GetAsync(fixture.BaseUrl + "/api/auth/me")).Status);
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserTheory]
    [InlineData(1920)]
    [InlineData(768)]
    [InlineData(360)]
    public async Task AuthAndProfileRemainAccessibleAtEachWidth(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"profile-{width}.png"),
                FullPage = true
            }
        );
        await page.GotoAsync("/login.html");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        await page.ScreenshotAsync(
            new()
            {
                Path = BrowserFixture.ScreenshotPath($"login-{width}.png"),
                FullPage = true
            }
        );
    }

    [BrowserFact]
    public async Task LoginLockoutAndRetryAfterAreVisibleWithoutEnumeration()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        for (var i = 0; i < 5; i++)
        {
            await FillLogin(page, email, "Incorrect!Password42");
            await Expect(page.Locator("#formMessage")).ToContainTextAsync("Неправильний логін або пароль");
        }

        await FillLogin(page, email);
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("Неправильний логін або пароль");
        fixture.Clock.Advance(TimeSpan.FromMinutes(15));
        await Login(page, email);
        await page.GotoAsync("/login.html");
        await page.RouteAsync("**/api/auth/login", route =>
            route.FulfillAsync(
                new()
                {
                    Status = 429,
                    ContentType = "application/problem+json",
                    Headers = new Dictionary<string, string> { ["Retry-After"] = "1" },
                    Body = "{\"title\":\"Забагато запитів\"}",
                }
            )
        );
        await FillLogin(page, email);
        await Expect(page.Locator("#formMessage")).ToContainTextAsync("1 с");
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Увійти",
            Exact = true
        })).ToBeDisabledAsync();
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Увійти",
            Exact = true
        }))
            .ToBeEnabledAsync(new()
            {
                Timeout = 3000
            });
    }

    [BrowserFact]
    public async Task FavoriteFailureAndDuplicatePressesKeepConfirmedState()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        var email = Email();
        await Register(page, email);
        await Login(page, email);
        await GuestBrowserTests.SearchKyiv(page);
        await page.RouteAsync("**/api/favorites/*", route =>
            route.FulfillAsync(
                new()
                {
                    Status = 503,
                    ContentType = "application/problem+json",
                    Body = "{\"title\":\"Недоступно\"}",
                }
            )
        );
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#notice")).ToContainTextAsync("недоступний");
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "false");
        await page.UnrouteAsync("**/api/favorites/*");
        var puts = 0;
        await page.RouteAsync("**/api/favorites/*", async route =>
        {
            if (route.Request.Method == "PUT")
                Interlocked.Increment(ref puts);
            await Task.Delay(200);
            await route.ContinueAsync();
        });
        await page.Locator("#favoriteButton").DblClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.Equal(1, puts);
    }
}
