using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class ProfileUxBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private static async Task OpenProfile(IPage page)
    {
        await page.GotoAsync("/");
        await GeolocationAccessBrowserTests.SignIn(page);
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#privateContent")).ToBeVisibleAsync();
    }

    private static async Task ChooseKyiv(IPage page)
    {
        await page.Locator("#defaultSearch input").FillAsync("Kyiv");
        await page.Locator("#defaultSearch [role=option]").ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex("Місто вибрано|Це місто вже вибрано")
        );
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
    }

    [BrowserTheory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task DefaultCityCaptionKeepsLabelAppearanceAndSearchName(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        var caption = page.Locator("#settingsForm .field-label");
        await Expect(caption).ToHaveTextAsync("Місто за замовчуванням");
        Assert.True(await caption.EvaluateAsync<bool>(
            """
            el => {
                const original = document.createElement('label');
                original.textContent = el.textContent;
                el.replaceWith(original);
                const properties = ['fontSize', 'fontWeight', 'color', 'marginTop', 'marginBottom'];
                const oldStyle = properties.map(p => getComputedStyle(original)[p]);
                const oldBox = original.getBoundingClientRect().toJSON();
                original.replaceWith(el);
                const newStyle = properties.map(p => getComputedStyle(el)[p]);
                const newBox = el.getBoundingClientRect().toJSON();
                return JSON.stringify(oldStyle) === JSON.stringify(newStyle)
                    && JSON.stringify(oldBox) === JSON.stringify(newBox);
            }
            """
        ));
        var search = page.GetByRole(AriaRole.Combobox, new()
        {
            Name = "Пошук міста за замовчуванням"
        });
        await search.FocusAsync();
        await Expect(search).ToBeFocusedAsync();
        await search.PressAsync("Tab");
        await Expect(caption).Not.ToBeFocusedAsync();
    }

    [BrowserFact]
    public async Task SavedCitySelectionNeverClaimsCityChangesOrWritesSettings()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Джерела пошуку",
            Exact = true
        })).ToHaveCountAsync(0);
        var submit = page.Locator("#settingsForm button[type=submit]");
        await ChooseKyiv(page);
        var notice = page.Locator("#settingsMessage");
        await Expect(notice).ToContainTextAsync("Місто вибрано");
        Assert.True(await notice.EvaluateAsync<bool>("el=>el.closest('section').querySelector('#settingsForm')!==null"));
        await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
        await submit.ClickAsync();
        await Expect(notice).ToContainTextAsync("Налаштування збережено");
        await Expect(page.Locator("#defaultSearch input")).ToHaveValueAsync("");
        await page.GotoAsync("/");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await page.Locator("#favoriteButton").ClickAsync();
        await Expect(page.Locator("#favoriteButton")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GotoAsync("/profile.html");
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        var history = await page.EvaluateAsync<string>("localStorage.getItem('meteo.history.v1')");
        Assert.False(string.IsNullOrWhiteSpace(history));
        var writes = 0;
        page.Request += (_, r) =>
        {
            if (r.Method == "PUT" && r.Url.Contains("/api/profile/settings"))
                Interlocked.Increment(ref writes);
        };
        await ChooseKyiv(page);
        await Expect(submit).ToBeDisabledAsync();
        await Expect(notice).ToHaveTextAsync("Це місто вже вибрано за замовчуванням.");
        await Expect(page.Locator("#defaultSearch input")).ToHaveValueAsync("");
        await page.Locator("#settingsForm").EvaluateAsync("form=>form.requestSubmit()");
        Assert.Equal(0, writes);
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await ChooseKyiv(page);
        await Expect(submit).ToBeEnabledAsync();
        await Expect(notice).ToHaveTextAsync("Це місто вже вибрано за замовчуванням.");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        await page.Locator("#temperatureUnit").SelectOptionAsync("C");
        await Expect(submit).ToBeDisabledAsync();
        await page.Locator("#defaultSearch input").FillAsync("Житомир");
        await Expect(notice).ToBeHiddenAsync();
        await page.Locator("#defaultSearch [role=option]").ClickAsync();
        await Expect(notice).ToContainTextAsync("Місто вибрано");
        await Expect(submit).ToBeEnabledAsync();
        Assert.Equal(0, writes);
        Assert.Equal(history, await page.EvaluateAsync<string>("localStorage.getItem('meteo.history.v1')"));
        await Expect(page.Locator("#profileFavorites .favorite-row")).ToHaveCountAsync(1);
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SectionMessagesAndDisabledStylesRemainDistinct(bool dark)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(dark ? 1920 : 360);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new()
        {
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await OpenProfile(page);
        var name = page.Locator("#nameForm button[type=submit]");
        var settings = page.Locator("#settingsForm button[type=submit]");
        var disabledColor = await name.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor");
        await name.HoverAsync();
        Assert.Equal(disabledColor, await name.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await page.Locator("#displayName").FillAsync("Змінене ім’я");
        Assert.NotEqual(disabledColor, await name.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await name.ClickAsync();
        await Expect(page.Locator("#nameMessage")).ToContainTextAsync("Ім’я збережено");
        await ChooseKyiv(page);
        await Expect(page.Locator("#nameMessage")).ToContainTextAsync("Ім’я збережено");
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Місто вибрано");
        await settings.ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await Expect(settings).ToBeDisabledAsync();
        Assert.Equal(disabledColor, await settings.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await settings.HoverAsync();
        Assert.Equal(disabledColor, await settings.EvaluateAsync<string>("el=>getComputedStyle(el).backgroundColor"));
        await page.Locator("#displayName").FillAsync("Нова чернетка");
        await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await Expect(page.Locator("#settingsMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath($"profile-scoped-{dark}.png"),
            FullPage = true
        });
    }

    [BrowserFact]
    public async Task SettingsVersionConflictIsLocalAndPreservesDraft()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        await ChooseKyiv(page);
        var other = await context.NewPageAsync();
        await other.GotoAsync("/profile.html");
        await other.Locator("#temperatureUnit").SelectOptionAsync("F");
        await other.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(other.Locator("#settingsMessage")).ToContainTextAsync("Налаштування збережено");
        await page.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToContainTextAsync("іншій сесії");
        await Expect(page.Locator("#settingsMessage")).ToHaveAttributeAsync("role", "alert");
        await Expect(page.Locator("#settingsMessage #reloadProfile")).ToBeVisibleAsync();
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("C");
        await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
        await page.Locator("#reloadProfile").ClickAsync();
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        await Expect(page.Locator("#currentDefault")).ToHaveTextAsync("Місто не вибрано");
        await Expect(page.Locator("#settingsForm button[type=submit]")).ToBeDisabledAsync();
    }

    [BrowserFact]
    public async Task EffectiveChangesGateWritesAndClearingOnlyEditsDraft()
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        var writes = 0;
        page.Request += (_, r) =>
        {
            if (r.Method == "PUT" && r.Url.Contains("/api/profile"))
                Interlocked.Increment(ref writes);
        };
        var name = page.Locator("#nameForm button[type=submit]");
        var settings = page.Locator("#settingsForm button[type=submit]");
        await Expect(name).ToBeDisabledAsync();
        await Expect(settings).ToBeDisabledAsync();
        await Expect(page.Locator("#clearDefault")).ToBeDisabledAsync();
        await page.Locator("#displayName").FillAsync("  Geo   fixture  ");
        await Expect(name).ToBeDisabledAsync();
        await page.Locator("#nameForm").EvaluateAsync("form=>form.requestSubmit()");
        await page.Locator("#settingsForm").EvaluateAsync("form=>form.requestSubmit()");
        Assert.Equal(0, writes);
        await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#settingsMessage")).ToBeHiddenAsync();
        await page.Locator("#displayName").FillAsync("Нове ім’я");
        await Expect(name).ToBeEnabledAsync();
        await page.Locator("#displayName").FillAsync("Geo fixture");
        await Expect(name).ToBeDisabledAsync();
        await page.Locator("#displayName").FillAsync("Нове ім’я");
        await name.ClickAsync();
        await Expect(page.Locator("#nameMessage")).ToContainTextAsync("Ім’я збережено");
        await Expect(name).ToBeDisabledAsync();
        await page.Locator("#displayName").FillAsync("Інше ім’я");
        await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
        await Expect(page.Locator("#settingsMessage")).ToBeHiddenAsync();
        await page.Locator("#displayName").FillAsync("Нове ім’я");
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await Expect(settings).ToBeEnabledAsync();
        await page.Locator("#temperatureUnit").SelectOptionAsync("C");
        await Expect(settings).ToBeDisabledAsync();
        await ChooseKyiv(page);
        await settings.ClickAsync();
        await Expect(settings).ToBeDisabledAsync();
        await Expect(page.Locator("#defaultSearch input")).ToHaveValueAsync("");
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        await ChooseKyiv(page);
        await Expect(settings).ToBeDisabledAsync();
        var beforeClear = writes;
        await page.Locator("#clearDefault").ClickAsync();
        await Expect(settings).ToBeEnabledAsync();
        Assert.Equal(beforeClear, writes);
        await ChooseKyiv(page);
        await Expect(settings).ToBeDisabledAsync();
        await page.Locator("#clearDefault").ClickAsync();
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await settings.ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToHaveTextAsync("Налаштування збережено.");
        await Expect(settings).ToBeDisabledAsync();
        await page.ReloadAsync();
        await Expect(page.Locator("#currentDefault")).ToHaveTextAsync("Місто не вибрано");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        Assert.Equal(3, writes);
    }

    [BrowserFact]
    public async Task FailedSettingsWritePreservesCityUnitAndSearch()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        await ChooseKyiv(page);
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        await page.RouteAsync("**/api/profile/settings", route => route.FulfillAsync(new()
        {
            Status = 503,
            ContentType = "application/problem+json",
            Body = "{\"code\":\"account_storage_unavailable\"}"
        }));
        await page.Locator("#settingsForm button[type=submit]").ClickAsync();
        await Expect(page.Locator("#settingsMessage")).ToHaveClassAsync("notice error");
        await Expect(page.Locator("#currentDefault")).ToContainTextAsync("Київ");
        await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("F");
        await Expect(page.Locator("#defaultSearch input")).ToHaveValueAsync("");
        await Expect(page.Locator("#settingsForm button[type=submit]")).ToBeEnabledAsync();
    }

    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateSavePreservesNewerDraftAndUnsubmittedSection(bool settings)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync(settings ? "**/api/profile/settings" : "**/api/profile", async route =>
        {
            if (route.Request.Method != "PUT")
            {
                await route.ContinueAsync();
                return;
            }
            var response = await route.FetchAsync();
            arrived.TrySetResult();
            await release.Task;
            await route.FulfillAsync(new()
            {
                Response = response
            });
        });
        await page.Locator("#displayName").FillAsync("Перша чернетка");
        await page.Locator("#temperatureUnit").SelectOptionAsync("F");
        var submit = page.Locator(settings ? "#settingsForm button[type=submit]" : "#nameForm button[type=submit]");
        try
        {
            await submit.ClickAsync();
            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(submit).ToBeDisabledAsync();
            await page.Locator("#displayName").FillAsync("Новіша чернетка");
            await page.Locator("#temperatureUnit").SelectOptionAsync("C");
            release.TrySetResult();
            await Expect(page.Locator("#nameForm button[type=submit]")).ToBeEnabledAsync();
            await Expect(page.Locator("#displayName")).ToHaveValueAsync("Новіша чернетка");
            await Expect(page.Locator("#temperatureUnit")).ToHaveValueAsync("C");
            await Expect(page.Locator("#profileMessage")).ToBeHiddenAsync();
            await Expect(page.Locator("#nameMessage")).ToBeHiddenAsync();
            await Expect(page.Locator("#settingsMessage")).ToBeHiddenAsync();
            if (settings)
                await Expect(submit).ToBeEnabledAsync();
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [BrowserTheory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("unavailable")]
    public async Task EmailIsSelectableAndCopyReportsActualOutcome(string mode)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        var email = await page.Locator("#profileEmail").InnerTextAsync();
        Assert.Equal("span", await page.Locator("#profileEmail").EvaluateAsync<string>("el=>el.tagName.toLowerCase()"));
        await page.EvaluateAsync("""
            mode => Object.defineProperty(navigator, 'clipboard', {
              configurable: true,
              value: mode === 'unavailable' ? undefined : {
                writeText: async text => {
                  if (mode === 'failure') throw new Error('blocked');
                  window.copiedEmail = text;
                }
              }
            })
            """, mode);
        var copy = page.GetByRole(AriaRole.Button, new()
        {
            Name = "Копіювати",
            Exact = true
        });
        await copy.FocusAsync();
        await copy.PressAsync("Enter");
        await Expect(page.Locator("#nameForm [role=status]")).ToContainTextAsync(mode == "success" ? "Скопійовано" : "скопіюйте вручну");
        if (mode == "success")
            Assert.Equal(email, await page.EvaluateAsync<string>("window.copiedEmail"));
        else
            Assert.DoesNotContain("Скопійовано", await page.Locator("#nameForm").InnerTextAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
    }

    [BrowserTheory]
    [InlineData(360)]
    [InlineData(1920)]
    public async Task PasswordDisclosureClearsFieldsAndTemporaryStates(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        await OpenProfile(page);
        var toggle = page.Locator("#toggleChangePassword");
        var panel = page.Locator("#changePasswordPanel");
        await Expect(panel).ToBeHiddenAsync();
        await toggle.FocusAsync();
        await toggle.PressAsync("Enter");
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await page.Locator("#change-newPassword").FillAsync("Їжачок1!абв");
        await page.Locator("#change-confirmPassword").FillAsync("Інший");
        await Expect(panel.Locator("[data-met=true]")).ToHaveCountAsync(5);
        await Expect(panel.Locator(".password-match")).ToHaveTextAsync("Паролі не збігаються");
        await panel.Locator(".password-toggle").Nth(1).ClickAsync();
        await Expect(page.Locator("#change-newPassword")).ToHaveAttributeAsync("type", "text");
        await toggle.FocusAsync();
        await toggle.PressAsync("Space");
        await Expect(panel).ToBeHiddenAsync();
        await Expect(toggle).ToBeFocusedAsync();
        await toggle.PressAsync("Space");
        foreach (var input in await panel.Locator("input").AllAsync())
        {
            await Expect(input).ToHaveValueAsync("");
            await Expect(input).ToHaveAttributeAsync("type", "password");
        }
        await Expect(panel.Locator(".password-match")).ToBeHiddenAsync();
        await Expect(panel.Locator("[data-met=true]")).ToHaveCountAsync(0);
        await toggle.PressAsync("Tab");
        await Expect(page.Locator("#change-currentPassword")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(toggle).ToBeFocusedAsync();
    }
}
