using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class FavoriteLimitSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private async Task<Guid[]> Cities(int count = 8)
    {
        await using var db = sql.CreateContext();
        var rows = Enumerable
            .Range(0, count)
            .Select(i => new Location
            {
                Name = "Локація " + i,
                Country = "Україна",
                Latitude = 50m,
                Longitude = 30m,
                CoordinateKey = "50.0000,30.0000",
                TimeZoneId = "Europe/Kyiv",
                ExternalId = Guid.NewGuid().ToString("N"),
                GeocodingProvider = "fixture",
                CreatedAtUtc = DateTimeOffset.UtcNow,
            })
            .ToArray();
        db.Locations.AddRange(rows);
        await db.SaveChangesAsync();
        return rows.Select(x => x.Id).ToArray();
    }

    private static async Task<ProfileLocation[]> Read(AccountTestHost host)
    {
        using var r = await host.Client.GetAsync("/api/favorites");
        Assert.True(r.Headers.CacheControl!.NoStore);
        Assert.True(Guid.TryParse(r.Headers.GetValues("X-Meteo-UserId").Single(), out _));
        return (await r.Content.ReadFromJsonAsync<ProfileLocation[]>())!;
    }

    private static async Task Limit(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "favorite_limit_reached",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
        );
    }

    [SqlServerFact]
    public async Task ConcurrentRemovalRepeatPutAndNewPutPreserveCapacity()
    {
        var cities = await Cities();
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        await host.Csrf();
        foreach (var city in cities.Take(5))
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + city)).StatusCode);
        var remove = host.Send("DELETE", "/api/favorites/" + cities[0]);
        var repeat = host.Send("PUT", "/api/favorites/" + cities[1]);
        var add = host.Send("PUT", "/api/favorites/" + cities[5]);
        await Task.WhenAll(remove, repeat, add);
        Assert.Equal(HttpStatusCode.NoContent, (await remove).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await repeat).StatusCode);
        var inserted = (await add).StatusCode == HttpStatusCode.NoContent;
        if (!inserted)
            await Limit(await add);
        var final = (await Read(host)).Select(x => x.LocationId);
        var expected = cities.Skip(1).Take(inserted ? 5 : 4);
        Assert.Equal(expected.Order(), final.Order());
    }

    [SqlServerFact]
    public async Task FavoriteWritesRacingAccountDeletionCannotLeavePrivateRows()
    {
        var cities = await Cities();
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var ownerId = (await host.Client.GetFromJsonAsync<JsonElement>("/api/profile")).GetProperty("userId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[0])).StatusCode);
        using var other = host.App.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await host.Login(client: other)).StatusCode);
        await host.Csrf();
        await host.Csrf(other);
        var delete = host.Send(
            "DELETE",
            "/api/profile",
            new
            {
                currentPassword = AccountTestHost.Password,
                confirmed = true
            },
            other
        );
        var put = host.Send("PUT", "/api/favorites/" + cities[1]);
        var remove = host.Send("DELETE", "/api/favorites/" + cities[0]);
        await Task.WhenAll(delete, put, remove);
        Assert.Equal(HttpStatusCode.NoContent, (await delete).StatusCode);
        Assert.All(new[] { await put, await remove }, r =>
            Assert.Contains(r.StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Unauthorized })
        );
        await using var db = sql.CreateContext();
        Assert.False(await db.Users.AnyAsync(x => x.Id == ownerId));
        Assert.False(await db.FavoriteLocations.AnyAsync(x => x.UserId == ownerId));
        Assert.Equal(cities.Length, await db.Locations.CountAsync(x => cities.Contains(x.Id)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/favorites")).StatusCode);
    }

    [SqlServerFact]
    public async Task FivePersistAcrossLoginRepeatPutSucceedsAndDeleteFreesPlaceWithoutChangingDefault()
    {
        var cities = await Cities();
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        Assert.Empty(await Read(host));
        var profile = await host.Client.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "C",
                        defaultLocationId = cities[0],
                        version = profile.GetProperty("version").GetString(),
                    }
                )
            ).StatusCode
        );
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[i])).StatusCode);
            Assert.Equal(i + 1, (await Read(host)).Length);
        }

        await Limit(await host.Send("PUT", "/api/favorites/" + cities[5]));
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[0])).StatusCode);
        await host.Send("POST", "/api/auth/logout");
        await host.Login();
        Assert.Equal(5, (await Read(host)).Length);
        await host.Send("DELETE", "/api/favorites/" + cities[0]);
        Assert.Equal(
            cities[0],
            (await host.Client.GetFromJsonAsync<JsonElement>("/api/profile"))
                .GetProperty("defaultLocation")
                .GetProperty("locationId")
                .GetGuid()
        );
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[5])).StatusCode);
        Assert.Equal(5, (await Read(host)).Length);
    }

    [SqlServerFact]
    public async Task ConcurrentDifferentAddsCannotCrossFiveAndOwnersAreIndependent()
    {
        var cities = await Cities(12);
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        await a.Register();
        await a.Login();
        await b.Register();
        await b.Login();
        foreach (var city in cities.Take(4))
            await a.Send("PUT", "/api/favorites/" + city);
        await a.Csrf();
        var replies = await Task.WhenAll(cities.Skip(4).Select(c => a.Send("PUT", "/api/favorites/" + c)));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.NoContent);
        foreach (var rejected in replies.Where(r => r.StatusCode != HttpStatusCode.NoContent))
            await Limit(rejected);
        Assert.Equal(5, (await Read(a)).Length);
        Assert.Empty(await Read(b));
        foreach (var city in cities.Take(5))
            Assert.Equal(HttpStatusCode.NoContent, (await b.Send("PUT", "/api/favorites/" + city)).StatusCode);
        await Limit(await b.Send("PUT", "/api/favorites/" + cities[5]));
        Assert.Equal(5, (await Read(b)).Length);
    }

    [SqlServerFact]
    public async Task LegacySevenAreNotDeletedAndRemainReadableAndRemovable()
    {
        var cities = await Cities();
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        await using (var db = sql.CreateContext())
        {
            var owner = (await db.Users.SingleAsync(x => x.Email == host.Email)).Id;
            db.FavoriteLocations.AddRange(
                cities
                    .Take(7)
                    .Select(c => new FavoriteLocation
                    {
                        UserId = owner,
                        LocationId = c,
                        CreatedAtUtc = DateTimeOffset.UtcNow,
                    })
            );
            await db.SaveChangesAsync();
        }

        Assert.Equal(7, (await Read(host)).Length);
        await Limit(await host.Send("PUT", "/api/favorites/" + cities[7]));
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[0])).StatusCode);
        foreach (var city in cities.Take(2))
            await host.Send("DELETE", "/api/favorites/" + city);
        await Limit(await host.Send("PUT", "/api/favorites/" + cities[7]));
        await host.Send("DELETE", "/api/favorites/" + cities[2]);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("PUT", "/api/favorites/" + cities[7])).StatusCode);
        Assert.Equal(5, (await Read(host)).Length);
    }

    [SqlServerFact]
    public async Task LimitDoesNotBypassAuthenticationCsrfOrLocationValidation()
    {
        var cities = await Cities();
        await using var host = new AccountTestHost(sql.ConnectionString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send("PUT", "/api/favorites/" + cities[0])).StatusCode);
        await host.Register();
        await host.Login();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await host.Client.PutAsync("/api/favorites/" + cities[0], null)).StatusCode
        );
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send("PUT", "/api/favorites/" + Guid.NewGuid())).StatusCode);
        Assert.Empty(await Read(host));
    }
}
