using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer"), Trait("Category", "SqlServer")]
public sealed class ForecastSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task ConfirmedLocationReadUsesRealSqlAndForecastDoesNotWriteSnapshots()
    {
        await using var db = sql.CreateContext();
        var location = new Infrastructure.Persistence.Entities.Location
        {
            Latitude = 50.4546m,
            Longitude = 30.5238m,
            CoordinateKey = "50.4546,30.5238",
            Name = "Київ",
            Country = "Україна",
            TimeZoneId = "Europe/Kyiv",
            CreatedAtUtc = ForecastsHttpTests.Now,
        };
        db.Locations.Add(location);
        await db.SaveChangesAsync();
        await using var app = new ApplicationFactory(sql.ConnectionString, configure: s =>
            ForecastsHttpTests.Configure(s)
        );
        using var client = app.CreateHttpsClient();
        Assert.Equal(
            System.Net.HttpStatusCode.OK,
            (await client.GetAsync("/api/forecasts?locationId=" + location.Id)).StatusCode
        );
        Assert.Equal(0, await db.ForecastSnapshots.CountAsync());
        Assert.Equal(0, await db.ForecastPoints.CountAsync());
        Assert.Equal(0, await db.ProviderResponses.CountAsync());
        await using var scope = app.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<IConfirmedLocationReader>();
        Assert.Equal(location.Id, (await reader.GetByIdAsync(location.Id, default))!.LocationId);
        Assert.Null(await reader.GetByIdAsync(Guid.NewGuid(), default));
    }
}
