using System.Net;

namespace MeteoAgregat.IntegrationTests;

public sealed class FrontendHostingTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/login.html")]
    [InlineData("/register.html")]
    [InlineData("/forgot-password.html")]
    [InlineData("/reset-password.html")]
    [InlineData("/profile.html")]
    [InlineData("/terms.html")]
    public async Task HtmlPagesAreLocalSecuredAndNeverReplaceApiNotFound(string path)
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains("script-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        if (path == "/reset-password.html")
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("lang=\"uk\"", body);
        Assert.DoesNotContain("<script>", body);
        using var missing = await client.GetAsync("/api/not-a-ui-route");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType!.MediaType);
    }
}
