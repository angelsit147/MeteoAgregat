namespace MeteoAgregat.IntegrationTests;

public sealed class UsabilityOpenApiTests(OpenApiFixture api) : IClassFixture<OpenApiFixture>
{
    [Fact]
    public void FavoriteLimitAndOwnerHeaderAreDocumented()
    {
        var put = api.Operation("/api/favorites/{locationId}", "put");
        Assert.Contains(
            "favorite_limit_reached",
            put.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()
        );
        Assert.Equal(
            "uuid",
            put.GetProperty("responses")
                .GetProperty("204")
                .GetProperty("headers")
                .GetProperty("X-Meteo-UserId")
                .GetProperty("schema")
                .GetProperty("format")
                .GetString()
        );
    }

    [Fact]
    public void RegistrationMetadataHasRealPolicyAndFavoriteLimit()
    {
        var schema = api.Response("/api/auth/csrf", "get", "200");
        var props = schema.GetProperty("properties");
        Assert.True(props.TryGetProperty("favoriteLimit", out _));
        var policy = api.Schema(props.GetProperty("passwordPolicy")).GetProperty("properties");
        Assert.Equal(
            new[]
            {
                "maximumLength",
                "minimumLength",
                "requireDigit",
                "requireLowercase",
                "requireNonAlphanumeric",
                "requireUppercase",
                "requiredUniqueCharacters",
            }.Order(),
            policy.EnumerateObject().Select(x => x.Name).Order()
        );
    }
}
