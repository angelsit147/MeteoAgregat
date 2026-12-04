using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

[Trait("Category", "SqlServer")]
[Collection("SqlServer")]
public sealed class SqlSchemaTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task FixtureUsesOwnedPoolAndVerifiesAutoCloseOff()
    {
        var settings = new SqlConnectionStringBuilder(fixture.ConnectionString);
        Assert.Matches("^MeteoAgregatTests_[0-9a-f]{32}$", settings.InitialCatalog);
        Assert.StartsWith("MeteoTests_", settings.ApplicationName, StringComparison.Ordinal);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT database_id, is_auto_close_on FROM sys.databases WHERE database_id=DB_ID()";
        await using var state = await command.ExecuteReaderAsync();
        Assert.True(await state.ReadAsync());
        Assert.Equal(fixture.DatabaseId, state.GetInt32(0));
        Assert.False(state.GetBoolean(1));
    }

    [SqlServerFact]
    public async Task MigrationAppliesOnSql2022AndReadinessDetectsPendingMigration()
    {
        await using var database = fixture.CreateContext();
        var applied = (await database.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(5, applied.Length);
        Assert.EndsWith("_RememberedSession", applied[^1], StringComparison.Ordinal);
        Assert.Empty(await database.Database.GetPendingMigrationsAsync());
        Assert.False(database.Database.HasPendingModelChanges());
        var version = await database
            .Database.SqlQueryRaw<string>("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) AS [Value]")
            .SingleAsync();
        Assert.True(int.Parse(version.Split('.')[0]) >= 16, "SQL Server 2022 or newer is required.");
        var compatibility = await database
            .Database.SqlQueryRaw<int>(
                "SELECT CAST(compatibility_level AS int) AS [Value] FROM sys.databases WHERE name = DB_NAME()"
            )
            .SingleAsync();
        Assert.Equal(160, compatibility);
        await using var factory = new ApplicationFactory(fixture.ConnectionString);
        using var client = factory.CreateHttpsClient();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);

        var master = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = "master" };
        await using var pendingFactory = new ApplicationFactory(master.ConnectionString);
        using var pendingClient = pendingFactory.CreateHttpsClient();
        Assert.Equal(
            System.Net.HttpStatusCode.ServiceUnavailable,
            (await pendingClient.GetAsync("/health/ready")).StatusCode
        );
    }

    [SqlServerFact]
    public async Task NormalizedEmailAndFavoritesAreUniqueAndCoordinatesAreConstrained()
    {
        await using var database = fixture.CreateContext();
        var user = NewUser();
        var location = NewLocation();
        database.AddRange(user, location);
        await database.SaveChangesAsync();
        await using (var duplicate = fixture.CreateContext())
        {
            var secondUser = NewUser();
            secondUser.NormalizedEmail = user.NormalizedEmail;
            duplicate.Users.Add(secondUser);
            await AssertSqlConstraintAsync(() => duplicate.SaveChangesAsync(), 2601, 2627);
        }

        database.FavoriteLocations.Add(new()
        {
            UserId = user.Id,
            LocationId = location.Id
        });
        await database.SaveChangesAsync();
        await using (var duplicate = fixture.CreateContext())
        {
            duplicate.FavoriteLocations.Add(new()
            {
                UserId = user.Id,
                LocationId = location.Id
            });
            await AssertSqlConstraintAsync(() => duplicate.SaveChangesAsync(), 2601, 2627);
        }

        await using var invalid = fixture.CreateContext();
        var invalidLocation = NewLocation();
        invalidLocation.Latitude = 91;
        invalid.Locations.Add(invalidLocation);
        await AssertSqlConstraintAsync(() => invalid.SaveChangesAsync(), 547);
    }

    [SqlServerFact]
    public async Task ForeignKeysSettingsConcurrencyAndUserCascadePreserveSharedLocation()
    {
        await using var database = fixture.CreateContext();
        var user = NewUser();
        var location = NewLocation();
        var now = DateTimeOffset.UtcNow;
        database.AddRange(user, location);
        database.UserSettings.Add(new()
        {
            UserId = user.Id,
            DefaultLocationId = location.Id
        });
        database.FavoriteLocations.Add(new()
        {
            UserId = user.Id,
            LocationId = location.Id
        });
        database.AuthTickets.Add(
            new()
            {
                KeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                UserId = user.Id,
                ProtectedTicket = [1],
                CreatedAtUtc = now,
                LastActivityAtUtc = now,
                AbsoluteExpiresAtUtc = now.AddHours(1),
            }
        );
        database.PasswordResetStates.Add(
            new()
            {
                TokenDigest = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                UserId = user.Id,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddMinutes(30),
            }
        );
        await database.SaveChangesAsync();
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var a = await first.UserSettings.SingleAsync(x => x.UserId == user.Id);
        var b = await second.UserSettings.SingleAsync(x => x.UserId == user.Id);
        Assert.NotEmpty(a.RowVersion);
        a.TemperatureUnit = Core.Profiles.TemperatureUnit.F;
        await first.SaveChangesAsync();
        b.DefaultLocationId = null;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

        database.FavoriteLocations.Remove(await database.FavoriteLocations.SingleAsync(x => x.UserId == user.Id));
        await database.SaveChangesAsync();
        Assert.Equal(
            location.Id,
            (await first.UserSettings.AsNoTracking().SingleAsync(x => x.UserId == user.Id)).DefaultLocationId
        );
        database.ChangeTracker.Clear();
        database.Users.Remove(await database.Users.SingleAsync(x => x.Id == user.Id));
        await database.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.UserSettings.AnyAsync(x => x.UserId == user.Id));
        Assert.False(await verify.AuthTickets.AnyAsync(x => x.UserId == user.Id));
        Assert.False(await verify.PasswordResetStates.AnyAsync(x => x.UserId == user.Id));
        Assert.True(await verify.Locations.AnyAsync(x => x.Id == location.Id));
        verify.FavoriteLocations.Add(new()
        {
            UserId = Guid.NewGuid(),
            LocationId = location.Id
        });
        await AssertSqlConstraintAsync(() => verify.SaveChangesAsync(), 547);
    }

    [SqlServerFact]
    public async Task SnapshotsRollbackJsonChecksAndProviderCacheUniquenessUseRealSql()
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = new ForecastSnapshot
        {
            CacheKey = Guid.NewGuid().ToString("N"),
            TimeZoneId = "Europe/Kyiv",
            LocalStartDate = DateOnly.FromDateTime(now.UtcDateTime),
            AlgorithmVersion = "schema-test",
            ProviderConfigVersion = "schema-test",
            CollectionStartedAtUtc = now,
            AggregatedAtUtc = now.AddSeconds(1),
            ExpiresAtUtc = now.AddMinutes(10),
            Points = [new() { ValidAtUtc = now.AddHours(3), TemperatureC = null }],
        };
        await using (var database = fixture.CreateContext())
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            database.ForecastSnapshots.Add(snapshot);
            await database.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using (var verify = fixture.CreateContext())
        {
            Assert.False(await verify.ForecastSnapshots.AnyAsync(x => x.Id == snapshot.Id));
            Assert.False(await verify.ForecastPoints.AnyAsync(x => x.SnapshotId == snapshot.Id));
        }

        await using (var database = fixture.CreateContext())
        {
            database.ForecastSnapshots.Add(snapshot);
            await database.SaveChangesAsync();
            Assert.Null(
                (
                    await database.ForecastPoints.AsNoTracking().SingleAsync(x => x.SnapshotId == snapshot.Id)
                ).TemperatureC
            );
        }

        await using (var invalid = fixture.CreateContext())
        {
            var stored = await invalid.ForecastSnapshots.SingleAsync(x => x.Id == snapshot.Id);
            stored.ProvenanceJson = "not-json";
            await AssertSqlConstraintAsync(() => invalid.SaveChangesAsync(), 547);
        }

        var coordinateKey = Guid.NewGuid().ToString("N");
        await using (var database = fixture.CreateContext())
        {
            database.ProviderResponses.Add(NewProviderResponse(coordinateKey, now));
            await database.SaveChangesAsync();
        }

        await using (var duplicate = fixture.CreateContext())
        {
            duplicate.ProviderResponses.Add(NewProviderResponse(coordinateKey, now));
            await AssertSqlConstraintAsync(() => duplicate.SaveChangesAsync(), 2601, 2627);
        }

        await using var cleanup = fixture.CreateContext();
        cleanup.ForecastSnapshots.Remove(await cleanup.ForecastSnapshots.SingleAsync(x => x.Id == snapshot.Id));
        await cleanup.SaveChangesAsync();
        Assert.False(await cleanup.ForecastPoints.AnyAsync(x => x.SnapshotId == snapshot.Id));
    }

    private static ApplicationUser NewUser()
    {
        var id = Guid.NewGuid().ToString("N");
        return new()
        {
            UserName = id,
            NormalizedUserName = id.ToUpperInvariant(),
            Email = $"{id}@example.test",
            NormalizedEmail = $"{id}@EXAMPLE.TEST",
            DisplayName = "Schema test",
            TermsVersion = "test",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    private static Location NewLocation() =>
        new()
        {
            CoordinateKey = Guid.NewGuid().ToString("N"),
            Latitude = 50,
            Longitude = 30,
        };

    private static ProviderResponseCache NewProviderResponse(string key, DateTimeOffset now) =>
        new()
        {
            ProviderId = "schema-test",
            EndpointVersion = "v1",
            CoordinateKey = key,
            BodySchemaVersion = "v1",
            DownloadedAtUtc = now,
            ValidatedAtUtc = now,
            HttpExpiresAtUtc = now.AddMinutes(20),
            NextAllowedRequestAtUtc = now.AddMinutes(20),
        };

    private static async Task AssertSqlConstraintAsync(Func<Task<int>> action, params int[] numbers)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(action);
        var sql = Assert.IsType<SqlException>(exception.InnerException);
        Assert.Contains(sql.Number, numbers);
    }
}
