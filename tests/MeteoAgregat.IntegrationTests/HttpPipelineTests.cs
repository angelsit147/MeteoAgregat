using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MeteoAgregat.IntegrationTests;

public sealed class HttpPipelineTests
{
    [Fact]
    public async Task LivenessIsHealthyWithoutDatabaseConfiguration()
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            "Healthy",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString()
        );
    }

    [Fact]
    public async Task ReadinessReturns503WithoutLeakingMissingConfiguration()
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("ConnectionString", body);
        Assert.DoesNotContain("Exception", body);
    }

    [Fact]
    public async Task UnavailableSqlServerIsNotReportedAsReady()
    {
        await using var factory = new ApplicationFactory(
            "Server=tcp:127.0.0.1,1;Database=Unavailable;Integrated Security=true;Encrypt=true;Connect Timeout=1"
        );
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("127.0.0.1", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task UnhandledExceptionReturnsSafeProblemDetails(string environment)
    {
        await using var factory = new ApplicationFactory(environment: environment);
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/__tests/failure");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sensitive-canary", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("internal_error", json.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task ModelValidationAndNotFoundHaveStableErrorContracts()
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        using var invalid = await client.PostAsJsonAsync("/__tests/validation", new
        {
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var validation = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", validation.GetProperty("code").GetString());
        Assert.True(validation.GetProperty("errors").TryGetProperty("Name", out _));
        using var missing = await client.GetAsync("/api/not-implemented");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(
            "not_found",
            (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
        );
    }

    [Theory]
    [InlineData("text/html", "/__tests/failure", 500)]
    [InlineData("application/xml", "/__tests/failure", 500)]
    [InlineData("text/plain", "/missing", 404)]
    public async Task UnsupportedAcceptNeverLeaksDeveloperDiagnostics(string accept, string path, int status)
    {
        await using var factory = new ApplicationFactory();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Accept.ParseAdd(accept);
        using var response = await client.GetAsync(path);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sensitive-canary", body);
        Assert.DoesNotContain("StackTrace", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(status, json.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task OpenApiExistsOnlyInDevelopmentAndHttpRedirectsToHttps()
    {
        await using var development = new ApplicationFactory();
        using var client = development.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        await using var production = new ApplicationFactory(environment: "Production");
        using var productionClient = production.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.NotFound, (await productionClient.GetAsync("/openapi/v1.json")).StatusCode);

        using var http = development.CreateClient(
            new()
            {
                BaseAddress = new Uri("http://localhost"),
                AllowAutoRedirect = false
            }
        );
        using var redirect = await http.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, redirect.StatusCode);
        Assert.Equal("https://localhost:7243/health/live", redirect.Headers.Location?.AbsoluteUri);
    }
}
