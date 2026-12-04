using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class ForecastPresentationBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private const string ControlledPosition = """
        navigator.geolocation.getCurrentPosition = (success, error, options) => {
          window.geoOptions = options;
          window.geoSuccess = (latitude, longitude, accuracy) => success({coords:{latitude, longitude, accuracy}});
          window.geoError = code => error({code});
        };
        """;

    [BrowserTheory]
    [InlineData(12, false)]
    [InlineData(2500, true)]
    public async Task GpsReplacesPreviousSearchAndCommitsTheReturnedCoordinateForecast(int accuracy, bool approximate)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(360);
        await context.AddInitScriptAsync(ControlledPosition);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var oldUrl = page.Url;
        await page.Locator("#geolocate").ClickAsync();
        var options = await page.EvaluateAsync<JsonElement>("window.geoOptions");
        Assert.True(options.GetProperty("enableHighAccuracy").GetBoolean());
        Assert.Equal(0, options.GetProperty("maximumAge").GetInt32());
        Assert.Equal(10000, options.GetProperty("timeout").GetInt32());
        var loaded = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.EvaluateAsync("accuracy => window.geoSuccess(34.07089, -117.59289, accuracy)", accuracy);
        await page.Locator("#confirmLocation").ClickAsync();
        var response = await loaded;
        Assert.Equal(200, response.Status);
        using var json = JsonDocument.Parse(await response.TextAsync());
        var location = json.RootElement.GetProperty("location");
        Assert.Equal(34.0708m, location.GetProperty("latitude").GetDecimal());
        Assert.Equal(-117.5928m, location.GetProperty("longitude").GetDecimal());
        Assert.Equal("America/New_York", location.GetProperty("timeZoneId").GetString());
        await Expect(page.GetByRole(AriaRole.Combobox)).ToHaveValueAsync("");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Моя локація");
        await Expect(page.Locator("#locationSubtitle")).ToContainTextAsync($"±{accuracy} м");
        if (approximate)
            await Expect(page.Locator("#geoHint")).ToBeVisibleAsync();
        else
            await Expect(page.Locator("#geoHint")).ToBeHiddenAsync();
        Assert.NotEqual(oldUrl, page.Url);
        Assert.Contains(location.GetProperty("locationId").GetString()!, page.Url, StringComparison.Ordinal);
        await Expect(page.Locator("#history .location-item").First).ToContainTextAsync("Моя локація");
    }

    [BrowserTheory]
    [InlineData(0, "коректні координати")]
    [InlineData(1, "відхилено")]
    [InlineData(2, "Координати недоступні")]
    [InlineData(3, "Час визначення локації вичерпано")]
    public async Task InvalidPositionPermissionUnavailableAndTimeoutKeepExistingForecast(int error, string expected)
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(ControlledPosition);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        var previousUrl = page.Url;
        await page.Locator("#geolocate").ClickAsync();
        if (error == 0)
            await page.EvaluateAsync("window.geoSuccess(91, NaN, 1)");
        else
            await page.EvaluateAsync("code => window.geoError(code)", error);
        await Expect(page.Locator("#notice")).ToContainTextAsync(expected);
        await Expect(page.Locator("#geolocate")).ToBeEnabledAsync();
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        Assert.Equal(previousUrl, page.Url);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task InsecureContextExplainsHowToUseManualSearch()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync("Object.defineProperty(window, 'isSecureContext', { value: false })");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.Locator("#geolocate").ClickAsync();
        await Expect(page.Locator("#notice")).ToContainTextAsync("HTTPS");
        await GuestBrowserTests.SearchKyiv(page);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task LateGeolocationCannotReplaceManuallySelectedCity()
    {
        await fixture.Reset();
        await using var context = await fixture.Context();
        await context.AddInitScriptAsync(ControlledPosition);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.Locator("#geolocate").ClickAsync();
        await GuestBrowserTests.SearchKyiv(page);
        var previousUrl = page.Url;
        await page.EvaluateAsync("window.geoSuccess(34.07089, -117.59289, 25)");
        await Expect(page.Locator("#locationTitle")).ToHaveTextAsync("Київ");
        await Expect(page.Locator("#geolocate")).ToBeEnabledAsync();
        Assert.Equal(previousUrl, page.Url);
        Assert.Equal(4, fixture.ProviderCalls);
    }

    [BrowserFact]
    public async Task PastModelAndHourlyChanceAreDistinctAndPersistOnSqlCacheHit()
    {
        await fixture.Reset(BrowserFixture.Now.AddHours(1));
        fixture.Mode = "today-model";
        await using var context = await fixture.Context(360);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await GuestBrowserTests.SearchKyiv(page);
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("Імовірність опадів: 42%");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("Імовірність");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("11:00");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("12:00");
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("#metrics")).ToContainTextAsync("42%");
        var past = page.Locator("#timeline button.past-slot");
        await Expect(past).ToHaveCountAsync(1);
        await past.FocusAsync();
        await past.PressAsync("Enter");
        await Expect(page.Locator("#slotTime")).ToContainTextAsync("Розрахунок погоди");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("17%");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("07:00");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("08:00");
        await Expect(page.Locator("#weatherDetails")).ToBeVisibleAsync();
        await page.Locator("#weatherDetails > summary").ClickAsync();
        await Expect(page.Locator("[data-metric=humidity]")).ToContainTextAsync("62%");
        await Expect(page.Locator("[data-metric=visibility]")).ToContainTextAsync("Дані відсутні");
        await Expect(page.Locator("[data-metric=temperature]")).ToContainTextAsync("Розрахункова температура");
        await page.Locator("#timeline button:not(.past-slot)").First.ClickAsync();
        await Expect(page.Locator("#precipitation")).ToBeVisibleAsync();
        var hit = page.WaitForResponseAsync(r => r.Url.Contains("/api/forecasts?", StringComparison.Ordinal));
        await page.ReloadAsync();
        using var json = JsonDocument.Parse(await (await hit).TextAsync());
        Assert.True(json.RootElement.GetProperty("cacheHit").GetBoolean());
        Assert.Equal(4, fixture.ProviderCalls);
        await Expect(past).ToHaveCountAsync(1);
        await Expect(page.Locator("#timeline .time-slot")).ToHaveCountAsync(8);
        await Expect(page.Locator("#timeline .unavailable-slot").First).ToContainTextAsync("Дані недоступні");
        await Expect(page.Locator("#precipitation")).ToContainTextAsync("42%");
        await Expect(page.GetByRole(AriaRole.Tab)).ToHaveCountAsync(5);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }
}
