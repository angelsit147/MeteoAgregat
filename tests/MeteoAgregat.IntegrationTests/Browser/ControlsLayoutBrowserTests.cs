using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MeteoAgregat.IntegrationTests.Browser;

[Collection("SqlServer")]
public sealed class ControlsLayoutBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    [BrowserTheory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(390)]
    [InlineData(768)]
    [InlineData(1280)]
    [InlineData(1920)]
    public async Task BusySearchKeepsSpinnerNativeClearAndInfoInSeparateZones(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        var page = await context.NewPageAsync();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/locations/search?*", async route =>
        {
            arrived.TrySetResult();
            await release.Task;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = "[]"
            });
        });
        try
        {
            await page.GotoAsync("/");
            var input = page.GetByRole(AriaRole.Combobox);
            await input.FillAsync("Довга назва населеного пункту для перевірки активного пошуку");
            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(input).ToHaveAttributeAsync("aria-busy", "true");
            var box = (await input.BoundingBoxAsync())!;
            await Expect(page.GetByRole(AriaRole.Button, new()
            {
                Name = "Джерела пошуку",
                Exact = true
            })).ToHaveCountAsync(0);
            var spinner = await page.Locator(".search-widget").EvaluateAsync<float[]>("""
                el => {
                  const box = el.getBoundingClientRect(), style = getComputedStyle(el, '::after');
                  return [box.right-parseFloat(style.right)-parseFloat(style.width),
                    box.top+parseFloat(style.top),parseFloat(style.width),parseFloat(style.height)];
                }
                """);
            var cdp = await context.NewCDPSessionAsync(page);
            var native = (await cdp.SendAsync("DOM.getNodeForLocation", new Dictionary<string, object>
            {
                ["x"] = (int)(box.X + box.Width - 27),
                ["y"] = (int)(box.Y + box.Height / 2),
                ["includeUserAgentShadowDOM"] = true
            }))!.Value;
            var description = (await cdp.SendAsync("DOM.describeNode", new Dictionary<string, object>
            {
                ["backendNodeId"] = native.GetProperty("backendNodeId").GetInt32()
            }))!.Value;
            var nativeBox = (await cdp.SendAsync("DOM.getBoxModel", new Dictionary<string, object>
            {
                ["backendNodeId"] = native.GetProperty("backendNodeId").GetInt32()
            }))!.Value.GetProperty("model").GetProperty("border").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            Assert.True(nativeBox[0] > box.X + box.Width - 52, description.ToString());
            Assert.True(spinner[0] + spinner[2] + 6 <= nativeBox[0]);
            Assert.True(nativeBox[2] < box.X + box.Width);
            Assert.InRange(Math.Abs(spinner[1] + spinner[3] / 2 - box.Y - box.Height / 2), 0, 3);
            await page.ScreenshotAsync(new()
            {
                Path = BrowserFixture.ScreenshotPath($"busy-search-{width}.png")
            });
            await page.Mouse.ClickAsync(box.X + box.Width - 27, box.Y + box.Height / 2);
            await Expect(input).ToHaveValueAsync("");
            await Expect(input).ToHaveAttributeAsync("aria-busy", "false");
            await Expect(input).ToBeFocusedAsync();
            release.TrySetResult();
            await Expect(page.Locator(".search-results")).ToBeHiddenAsync();
            Assert.Equal(0, fixture.ProviderCalls);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [BrowserTheory]
    [InlineData(360)]
    [InlineData(1920)]
    public async Task NativeSearchClearAndCenteredDialogCloseKeepTheirActions(int width)
    {
        await fixture.Reset();
        await using var context = await fixture.Context(width);
        await context.AddInitScriptAsync("""
            navigator.geolocation.getCurrentPosition = success => {
              window.deliverGeo = () => {
                success({coords: {latitude: 50.45, longitude: 30.52, accuracy: 40}});
              };
            };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        var input = page.GetByRole(AriaRole.Combobox);
        await input.FillAsync("Довга назва населеного пункту для перевірки поля пошуку");
        await input.FocusAsync();
        var box = (await input.BoundingBoxAsync())!;
        var padding = await input.EvaluateAsync<float>("el=>parseFloat(getComputedStyle(el).paddingRight)");
        Assert.InRange(padding, 18, 22);
        await Expect(page.GetByRole(AriaRole.Button, new()
        {
            Name = "Джерела пошуку",
            Exact = true
        })).ToHaveCountAsync(0);
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath($"controls-search-{width}.png")
        });
        await page.Mouse.ClickAsync(box.X + box.Width - padding - 7, box.Y + box.Height / 2);
        await Expect(input).ToHaveValueAsync("");
        await Expect(page.Locator(".search-results")).ToBeHiddenAsync();
        await page.Locator("#geolocate").ClickAsync();
        await page.EvaluateAsync("window.deliverGeo()");
        var dialog = page.Locator("#locationConfirmation");
        await Expect(dialog).ToBeVisibleAsync();
        var close = dialog.GetByRole(AriaRole.Button, new()
        {
            Name = "Закрити підтвердження"
        });
        var button = (await close.BoundingBoxAsync())!;
        var icon = (await close.Locator("svg").BoundingBoxAsync())!;
        Assert.InRange(Math.Abs(button.X + button.Width / 2 - icon.X - icon.Width / 2), 0, 1);
        Assert.InRange(Math.Abs(button.Y + button.Height / 2 - icon.Y - icon.Height / 2), 0, 1);
        Assert.True(button.Height >= 44 && button.Width >= 44);
        Assert.Equal(0, fixture.ProviderCalls);
        await page.ScreenshotAsync(new()
        {
            Path = BrowserFixture.ScreenshotPath($"controls-dialog-{width}.png")
        });
        await close.ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(input).ToBeFocusedAsync();
        Assert.Equal(0, fixture.ProviderCalls);
    }
}
