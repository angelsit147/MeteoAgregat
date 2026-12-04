using System.Net;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Profiles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.IntegrationTests;

public sealed class OpenApiFixture : IAsyncLifetime
{
    public ApplicationFactory Factory { get; } = new();
    public HttpClient Client { get; private set; } = null!;
    public JsonDocument Document { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Client = Factory.CreateHttpsClient();
        using var response = await Client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    public async Task DisposeAsync()
    {
        Document.Dispose();
        Client.Dispose();
        await Factory.DisposeAsync();
    }

    public JsonElement Operation(string path, string method) =>
        Document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

    public JsonElement Schema(JsonElement schema)
    {
        while (schema.TryGetProperty("$ref", out var reference))
            schema = Document
                .RootElement.GetProperty("components")
                .GetProperty("schemas")
                .GetProperty(reference.GetString()!.Split('/')[^1]);
        return schema;
    }

    public JsonElement Response(string path, string method, string code) =>
        Schema(
            Operation(path, method)
                .GetProperty("responses")
                .GetProperty(code)
                .GetProperty("content")
                .GetProperty("application/json")
                .GetProperty("schema")
        );
}

public sealed class OpenApiContractTests(OpenApiFixture api) : IClassFixture<OpenApiFixture>
{
    [Theory]
    [InlineData("/api/auth/csrf", "get", "200,503")]
    [InlineData("/api/auth/register", "post", "201,400,403,409,413,429,503")]
    [InlineData("/api/auth/login", "post", "200,400,401,403,413,429,503")]
    [InlineData("/api/auth/logout", "post", "204,400,403,503")]
    [InlineData("/api/auth/me", "get", "200,401,503")]
    [InlineData("/api/auth/activity", "post", "204,400,401,403,429,503")]
    [InlineData("/api/auth/forgot-password", "post", "202,400,403,413,429,503")]
    [InlineData("/api/auth/reset-password", "post", "204,400,403,413,429,503")]
    [InlineData("/api/auth/change-password", "post", "204,400,401,403,409,413,429,503")]
    [InlineData("/api/profile", "get", "200,401,503")]
    [InlineData("/api/profile", "put", "200,400,401,403,409,413,503")]
    [InlineData("/api/profile/settings", "put", "200,400,401,403,404,409,413,503")]
    [InlineData("/api/profile", "delete", "204,400,401,403,409,413,429,503")]
    [InlineData("/api/favorites", "get", "200,401,503")]
    [InlineData("/api/favorites/{locationId}", "put", "204,400,401,403,404,409,503")]
    [InlineData("/api/favorites/{locationId}", "delete", "204,400,401,403,503")]
    public void ResponseCodesAndEmpty204MatchTheHttpContract(string path, string method, string codes)
    {
        var responses = api.Operation(path, method).GetProperty("responses");
        Assert.Equal(codes.Split(',').Order(), responses.EnumerateObject().Select(x => x.Name).Order());
        if (responses.TryGetProperty("204", out var empty))
            Assert.True(
                !empty.TryGetProperty("content", out var content) || !content.EnumerateObject().Any(),
                "204 must not advertise a body."
            );
        foreach (var error in responses.EnumerateObject().Where(x => int.Parse(x.Name) >= 400))
        {
            var schema = api.Schema(
                error.Value.GetProperty("content").GetProperty("application/problem+json").GetProperty("schema")
            );
            Assert.True(schema.GetProperty("properties").TryGetProperty("title", out _));
        }
    }

    [Fact]
    public async Task CsrfSchemaMatchesRealBootstrapIncludingTermsVersion()
    {
        var schema = api.Response("/api/auth/csrf", "get", "200");
        using var response = await api.Client.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var actual = body.RootElement.EnumerateObject().Select(x => x.Name).Order().ToArray();
        Assert.Equal(new[] { "favoriteLimit", "headerName", "passwordPolicy", "requestToken", "termsVersion" }, actual);
        Assert.Equal(actual, schema.GetProperty("properties").EnumerateObject().Select(x => x.Name).Order());
        Assert.Equal(actual, schema.GetProperty("required").EnumerateArray().Select(x => x.GetString()).Order());
        Assert.Equal("X-CSRF-TOKEN", body.RootElement.GetProperty("headerName").GetString());
    }

    [Fact]
    public void TemperatureUnitMatchesActualMvcStringSerialization()
    {
        var schema = api.Schema(
            api.Response("/api/profile", "get", "200").GetProperty("properties").GetProperty("temperatureUnit")
        );
        Assert.Equal("string", schema.GetProperty("type").GetString());
        Assert.Equal(new[] { "C", "F" }, schema.GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
        var options = api.Factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        Assert.Equal("\"C\"", JsonSerializer.Serialize(TemperatureUnit.C, options));
        Assert.Equal("\"F\"", JsonSerializer.Serialize(TemperatureUnit.F, options));
        var request = api.Schema(
            api.Operation("/api/profile/settings", "put")
                .GetProperty("requestBody")
                .GetProperty("content")
                .GetProperty("application/json")
                .GetProperty("schema")
        );
        var requestUnit = api.Schema(request.GetProperty("properties").GetProperty("temperatureUnit"));
        Assert.Equal(schema.GetProperty("enum").GetRawText(), requestUnit.GetProperty("enum").GetRawText());
    }

    [Fact]
    public void ResolveLocationHasTwoConditionalRequiredPairs()
    {
        var request = api.Operation("/api/locations/resolve", "post").GetProperty("requestBody");
        Assert.True(request.GetProperty("required").GetBoolean());
        var schema = api.Schema(request.GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        Assert.True(!schema.TryGetProperty("required", out var required) || required.GetArrayLength() == 0);
        var branches = schema.GetProperty("oneOf").EnumerateArray().ToArray();
        Assert.Equal(2, branches.Length);
        Assert.Equal(
            new[] { "externalId", "provider" },
            branches[0].GetProperty("required").EnumerateArray().Select(x => x.GetString()).Order()
        );
        Assert.Equal(
            new[] { "lat", "lon" },
            branches[1].GetProperty("required").EnumerateArray().Select(x => x.GetString()).Order()
        );
        Assert.Equal("null", branches[0].GetProperty("properties").GetProperty("lat").GetProperty("type").GetString());
        Assert.Equal(
            "null",
            branches[1].GetProperty("properties").GetProperty("provider").GetProperty("type").GetString()
        );
        var options = api.Factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var coordinates = JsonSerializer.Deserialize<ResolveLocationRequest>("{\"lat\":50.45,\"lon\":30.52}", options)!;
        Assert.Null(coordinates.Provider);
        Assert.Null(coordinates.ExternalId);
        Assert.Equal(50.45m, coordinates.Lat);
        var quoted = JsonSerializer.Deserialize<ResolveLocationRequest>(
            "{\"lat\":\"50.45\",\"lon\":\"30.52\"}",
            options
        )!;
        Assert.Equal(coordinates, quoted);
        Assert.Equal(
            new[] { "number", "string" },
            branches[1]
                .GetProperty("properties")
                .GetProperty("lat")
                .GetProperty("type")
                .EnumerateArray()
                .Select(x => x.GetString())
                .Order()
        );
        var reference = JsonSerializer.Deserialize<ResolveLocationRequest>(
            "{\"provider\":\"open-meteo\",\"externalId\":\"703448\"}",
            options
        )!;
        Assert.Null(reference.Lat);
        Assert.Null(reference.Lon);
    }

    [Fact]
    public void CookieAndCsrfSecurityAreAndCombinedWithoutRequiringLoginForAnonymousWrites()
    {
        var schemes = api.Document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.Equal("cookie", schemes.GetProperty("SessionCookie").GetProperty("in").GetString());
        Assert.Equal("__Host-MeteoAgregat.Auth", schemes.GetProperty("SessionCookie").GetProperty("name").GetString());
        Assert.Equal("header", schemes.GetProperty("CsrfToken").GetProperty("in").GetString());
        Assert.Equal("X-CSRF-TOKEN", schemes.GetProperty("CsrfToken").GetProperty("name").GetString());
        Assert.Equal("MeteoAgregat.Csrf", schemes.GetProperty("CsrfCookie").GetProperty("name").GetString());
        AssertSecurity("/api/auth/register", "post", "CsrfCookie", "CsrfToken");
        AssertSecurity("/api/auth/login", "post", "CsrfCookie", "CsrfToken");
        AssertSecurity("/api/auth/reset-password", "post", "CsrfCookie", "CsrfToken");
        AssertSecurity("/api/auth/change-password", "post", "CsrfCookie", "CsrfToken", "SessionCookie");
        AssertSecurity("/api/auth/me", "get", "SessionCookie");
        AssertSecurity("/api/profile/settings", "put", "CsrfCookie", "CsrfToken", "SessionCookie");
        AssertSecurity("/api/favorites/{locationId}", "delete", "CsrfCookie", "CsrfToken", "SessionCookie");
        AssertSecurity("/api/locations/resolve", "post", "CsrfCookie", "CsrfToken");
        Assert.False(api.Operation("/api/auth/csrf", "get").TryGetProperty("security", out _));
    }

    [Fact]
    public void RequiredCsrfAndOptionalOriginHeadersDoNotChangeReadContracts()
    {
        var parameters = api.Operation("/api/profile", "delete").GetProperty("parameters").EnumerateArray().ToArray();
        Assert.True(
            parameters
                .Single(x => x.GetProperty("name").GetString() == "X-CSRF-TOKEN")
                .GetProperty("required")
                .GetBoolean()
        );
        var origin = parameters.Single(x => x.GetProperty("name").GetString() == "Origin");
        Assert.True(!origin.TryGetProperty("required", out var required) || !required.GetBoolean());
        var read = api.Operation("/api/profile", "get");
        Assert.True(
            !read.TryGetProperty("parameters", out var reads)
                || !reads.EnumerateArray().Any(x => x.GetProperty("name").GetString() == "X-CSRF-TOKEN")
        );
    }

    [Fact]
    public void AnonymousSuccessResponseSchemasExposeOnlyTheirRealPayloadFields()
    {
        AssertFields("/api/auth/register", "post", "201", "userId");
        AssertFields("/api/auth/login", "post", "200", "authenticated");
        AssertFields("/api/auth/forgot-password", "post", "202", "message");
    }

    private void AssertFields(string path, string method, string code, params string[] names) =>
        Assert.Equal(
            names.Order(),
            api.Response(path, method, code).GetProperty("properties").EnumerateObject().Select(x => x.Name).Order()
        );

    private void AssertSecurity(string path, string method, params string[] names)
    {
        var alternatives = api.Operation(path, method).GetProperty("security").EnumerateArray().ToArray();
        Assert.Single(alternatives);
        Assert.Equal(names.Order(), alternatives[0].EnumerateObject().Select(x => x.Name).Order());
    }
}
