using System.Net;
using System.Text.Json;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class ProfileSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private async Task<Guid> City()
    {
        await using var db = sql.CreateContext();
        var city = new Location
        {
            Name = "Київ",
            Country = "Україна",
            TimeZoneId = "Europe/Kyiv",
            Latitude = 50.4546m,
            Longitude = 30.5238m,
            CoordinateKey = "50.4546,30.5238",
            GeocodingProvider = "fixture",
            ExternalId = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.Locations.Add(city);
        await db.SaveChangesAsync();
        return city.Id;
    }

    private static async Task<ProfileView> Profile(AccountTestHost host, HttpClient? client = null)
    {
        var response = await (client ?? host.Client).GetAsync("/api/profile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        return JsonSerializer.Deserialize<ProfileView>(
            await response.Content.ReadAsStringAsync(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
            }
        )!;
    }

    [SqlServerFact]
    public async Task IntegratedAccountProfileResetDeleteFlowPreservesOtherOwnerAndSharedWeather()
    {
        var location = await City();
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        Assert.Equal(HttpStatusCode.Created, (await a.Register()).StatusCode);
        await a.Login();
        await b.Register();
        await b.Login();
        var initial = await Profile(a);
        Assert.Equal(TemperatureUnit.C, initial.TemperatureUnit);
        Assert.Null(initial.DefaultLocation);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Send("PUT", "/api/favorites/" + location)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Send("PUT", "/api/favorites/" + location)).StatusCode);
        var settings = await a.Send(
            "PUT",
            "/api/profile/settings",
            new
            {
                temperatureUnit = "F",
                defaultLocationId = location,
                version = initial.Version,
            }
        );
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        var updated = await Profile(a);
        Assert.Equal(TemperatureUnit.F, updated.TemperatureUnit);
        Assert.Equal(location, updated.DefaultLocation!.LocationId);
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await a.Send("PUT", "/api/profile", new
                {
                    displayName = "  Нове   ім’я  ",
                    version = updated.Version
                })
            ).StatusCode
        );
        Assert.Equal("Нове ім’я", (await Profile(a)).DisplayName);
        Assert.Equal("[]", await (await b.Client.GetAsync("/api/favorites")).Content.ReadAsStringAsync());
        var copied = a.SavedCookie!;
        await a.Send("POST", "/api/auth/logout");
        using var replay = a.ReplayClient(copied);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/profile")).StatusCode);
        await a.Login();
        Assert.Equal(TemperatureUnit.F, (await Profile(a)).TemperatureUnit);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Send("DELETE", "/api/favorites/" + location)).StatusCode);
        Assert.Equal(location, (await Profile(a)).DefaultLocation!.LocationId);
        await a.Send("POST", "/api/auth/forgot-password", new
        {
            email = a.Email
        });
        using var anonymous = a.App.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.NoContent, (await a.Reset(client: anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Login()).StatusCode);
        await a.Login(password: AccountTestHost.NewPassword);
        await using var db = sql.CreateContext();
        var now = a.Clock.GetUtcNow();
        var norm = new WeatherNormalizer(new());
        var rows = Enum.GetValues<WeatherProviderId>()
            .Select(id =>
            {
                if (id == WeatherProviderId.MetNorway)
                    return ProviderResult.Fail(id, ProviderFailure.RefreshDeferred);
                var result = ForecastsHttpTests.Fixture(id);
                var grid = TimeAligner.CreateGrid(ForecastsHttpTests.Kyiv, [], now);
                return result with
                {
                    Forecast = result.Forecast! with
                    {
                        Source = new(now, now, null, null, null, WeatherTransport.Download, 200),
                        Points = grid.Slots.Select(t => result.Forecast.Points[0] with { ValidAtUtc = t }).ToArray(),
                    },
                };
            })
            .ToArray();
        var packet = new ConsensusCalculator(norm, new(norm)).Calculate(ForecastsHttpTests.Kyiv, rows, now, now);
        var key = a
            .App.Services.GetRequiredService<ForecastCacheKeyFactory>()
            .Create(packet.Location.Location.Coordinates, packet.Range.Zone.Id, now);
        var store = a.App.Services.GetRequiredService<IForecastStore>();
        Assert.Equal(ForecastSaveResult.Saved, await store.SaveAsync(key, new(packet, now.AddMinutes(30)), default));
        var old = a.SavedCookie!;
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await a.Send(
                    "DELETE",
                    "/api/profile",
                    new
                    {
                        currentPassword = AccountTestHost.NewPassword,
                        confirmed = true
                    }
                )
            ).StatusCode
        );
        using var oldCookie = a.ReplayClient(old);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldCookie.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Reset(client: anonymous)).StatusCode);
        Assert.False(await db.Users.AnyAsync(x => x.Id == initial.UserId));
        Assert.False(await db.UserSettings.AnyAsync(x => x.UserId == initial.UserId));
        Assert.False(await db.AuthTickets.AnyAsync(x => x.UserId == initial.UserId));
        Assert.False(await db.PasswordResetStates.AnyAsync(x => x.UserId == initial.UserId));
        Assert.True(await db.Locations.AnyAsync(x => x.Id == location));
        Assert.NotNull(await store.ReadAsync(key, default));
        using var guest = a.App.CreateHttpsClient();
        var forecast = await guest.GetAsync("/api/forecasts?locationId=" + location);
        Assert.Equal(HttpStatusCode.OK, forecast.StatusCode);
        using var weather = JsonDocument.Parse(await forecast.Content.ReadAsStringAsync());
        Assert.True(weather.RootElement.GetProperty("cacheHit").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await b.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task ParallelFavoritesAreIdempotentAndOwnerScoped()
    {
        var city = await City();
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        await a.Register();
        await a.Login();
        await b.Register();
        await b.Login();
        await a.Csrf();
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => a.Send("PUT", "/api/favorites/" + city)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        await b.Send("PUT", "/api/favorites/" + city);
        var id = (await Profile(a)).UserId;
        await using var db = sql.CreateContext();
        Assert.Equal(1, await db.FavoriteLocations.CountAsync(x => x.UserId == id && x.LocationId == city));
        await a.Send("DELETE", "/api/favorites/" + city);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Send("DELETE", "/api/favorites/" + city)).StatusCode);
        Assert.Contains(city.ToString(), await (await b.Client.GetAsync("/api/favorites")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await a.Send("PUT", "/api/favorites/" + Guid.NewGuid())).StatusCode);
    }

    [SqlServerFact]
    public async Task ProfileAndSettingsShareOptimisticVersionAndNeverTrustClientOwner()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var p = await Profile(host);
        var a = host.Send("PUT", "/api/profile", new
        {
            displayName = "Перша зміна",
            version = p.Version
        });
        var b = host.Send(
            "PUT",
            "/api/profile/settings",
            new
            {
                temperatureUnit = "F",
                defaultLocationId = (Guid?)null,
                version = p.Version,
            }
        );
        var results = await Task.WhenAll(a, b);
        Assert.Equal(
            new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            results.Select(r => r.StatusCode).OrderBy(x => (int)x)
        );
        var current = await Profile(host);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "PUT",
                    "/api/profile",
                    new
                    {
                        displayName = "x",
                        version = current.Version,
                        userId = Guid.NewGuid(),
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "PUT",
                    "/api/profile",
                    new
                    {
                        displayName = "x",
                        version = current.Version,
                        email = "another@example.invalid",
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "C",
                        defaultLocationId = Guid.NewGuid(),
                        version = current.Version,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "K",
                        defaultLocationId = (Guid?)null,
                        version = current.Version,
                    }
                )
            ).StatusCode
        );
    }

    [SqlServerFact]
    public async Task DefaultLocationDoesNotRequireFavoriteAndCanBeCleared()
    {
        var city = await City();
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var p = await Profile(host);
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "F",
                        defaultLocationId = city,
                        version = p.Version,
                    }
                )
            ).StatusCode
        );
        Assert.Equal("[]", await (await host.Client.GetAsync("/api/favorites")).Content.ReadAsStringAsync());
        p = await Profile(host);
        Assert.Equal(city, p.DefaultLocation!.LocationId);
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "C",
                        defaultLocationId = (Guid?)null,
                        version = p.Version,
                    }
                )
            ).StatusCode
        );
        Assert.Null((await Profile(host)).DefaultLocation);
    }

    [SqlServerFact]
    public async Task DeletionRequiresPasswordConfirmationAndRevokesAllSessions()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var first = host.SavedCookie!;
        using var other = host.App.CreateHttpsClient();
        await host.Login(client: other);
        var second = host.SavedCookie!;
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (
                await host.Send("DELETE", "/api/profile", new
                {
                    currentPassword = "Wrong!Password",
                    confirmed = true
                })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "DELETE",
                    "/api/profile",
                    new
                    {
                        currentPassword = AccountTestHost.Password,
                        confirmed = false
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await host.Send(
                    "DELETE",
                    "/api/profile",
                    new
                    {
                        currentPassword = AccountTestHost.Password,
                        confirmed = true
                    }
                )
            ).StatusCode
        );
        using var a = host.ReplayClient(first);
        using var b = host.ReplayClient(second);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (
                await host.Send(
                    "DELETE",
                    "/api/profile",
                    new
                    {
                        currentPassword = AccountTestHost.Password,
                        confirmed = true
                    }
                )
            ).StatusCode
        );
    }

    [SqlServerFact]
    public async Task PrivateRoutesRequireAuthenticationAndMutationCsrf()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        foreach (var path in new[] { "/api/profile", "/api/favorites", "/api/auth/me" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(path)).StatusCode);
        await host.Register();
        await host.Login();
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/profile")
        {
            Content = System.Net.Http.Json.JsonContent.Create(
                new
                {
                    currentPassword = AccountTestHost.Password,
                    confirmed = true
                }
            ),
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/profile")).StatusCode);
    }

    private sealed class CommitFailure : DbTransactionInterceptor
    {
        public bool Fail;

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            System.Data.Common.DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            if (Fail)
                throw new Microsoft.EntityFrameworkCore.DbUpdateException("fixture-commit-failure");
            return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }
    }

    [SqlServerFact]
    public async Task AccountDeletionAndPasswordResetRollbackEveryPrivateChange()
    {
        var fault = new CommitFailure();
        await using var host = new AccountTestHost(sql.ConnectionString, configure: s =>
            s.AddDbContext<MeteoDbContext>(o => o.AddInterceptors(fault))
        );
        await host.Register();
        await host.Login();
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        using var anonymous = host.App.CreateHttpsClient();
        fault.Fail = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Reset(client: anonymous)).StatusCode);
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (
                await host.Send(
                    "DELETE",
                    "/api/profile",
                    new
                    {
                        currentPassword = AccountTestHost.Password,
                        confirmed = true
                    }
                )
            ).StatusCode
        );
        fault.Fail = false;
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        Assert.True(await db.UserSettings.AnyAsync(x => x.UserId == user.Id));
        Assert.True(await db.AuthTickets.AnyAsync(x => x.UserId == user.Id));
        Assert.Null((await db.PasswordResetStates.SingleAsync(x => x.UserId == user.Id)).ConsumedAtUtc);
        Assert.Equal(HttpStatusCode.OK, (await host.Login()).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Reset(client: anonymous)).StatusCode);
    }

    [SqlServerFact]
    public async Task ProfileSettingsAndFavoritesSurviveWebRestartAndFreshLogin()
    {
        var keyDirectory = Path.Combine(Path.GetTempPath(), "MeteoAgregat.Tests", Guid.NewGuid().ToString("N"));
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        var city = await City();
        string cookie;
        string email;
        await using (var first = new AccountTestHost(sql.ConnectionString, clock, keyDirectory))
        {
            await first.Register();
            await first.Login();
            email = first.Email;
            await first.Send("PUT", "/api/favorites/" + city);
            var initial = await Profile(first);
            await first.Send(
                "PUT",
                "/api/profile/settings",
                new
                {
                    temperatureUnit = "F",
                    defaultLocationId = city,
                    version = initial.Version,
                }
            );
            var changed = await Profile(first);
            await first.Send(
                "PUT",
                "/api/profile",
                new
                {
                    displayName = "Після перезапуску",
                    version = changed.Version
                }
            );
            cookie = first.SavedCookie!;
        }

        await using var second = new AccountTestHost(sql.ConnectionString, clock, keyDirectory);
        using var replay = second.ReplayClient(cookie);
        var restored = await Profile(second, replay);
        Assert.Equal("Після перезапуску", restored.DisplayName);
        Assert.Equal(TemperatureUnit.F, restored.TemperatureUnit);
        Assert.Equal(city, restored.DefaultLocation!.LocationId);
        Assert.Contains(city.ToString(), await (await replay.GetAsync("/api/favorites")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await second.Login(email)).StatusCode);
        Assert.Equal("Після перезапуску", (await Profile(second)).DisplayName);
    }

    private sealed class WriteFailure : SaveChangesInterceptor
    {
        public bool Fail;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken token = default
        )
        {
            if (Fail)
                throw new DbUpdateException("fixture-write-failure");
            return base.SavingChangesAsync(eventData, result, token);
        }
    }

    [SqlServerFact]
    public async Task ProfileSettingsAndFavoriteWritesNeverReportFalseSuccess()
    {
        var city = await City();
        var fault = new WriteFailure();
        await using var host = new AccountTestHost(sql.ConnectionString, configure: s =>
            s.AddDbContext<MeteoDbContext>(o => o.AddInterceptors(fault))
        );
        await host.Register();
        await host.Login();
        var initial = await Profile(host);
        fault.Fail = true;
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (
                await host.Send("PUT", "/api/profile", new
                {
                    displayName = "Не збережено",
                    version = initial.Version
                })
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (
                await host.Send(
                    "PUT",
                    "/api/profile/settings",
                    new
                    {
                        temperatureUnit = "F",
                        defaultLocationId = city,
                        version = initial.Version,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Send("PUT", "/api/favorites/" + city)).StatusCode);
        fault.Fail = false;
        var after = await Profile(host);
        Assert.Equal(initial.DisplayName, after.DisplayName);
        Assert.Equal(initial.Version, after.Version);
        Assert.Equal(TemperatureUnit.C, after.TemperatureUnit);
        Assert.Equal("[]", await (await host.Client.GetAsync("/api/favorites")).Content.ReadAsStringAsync());
    }
}
