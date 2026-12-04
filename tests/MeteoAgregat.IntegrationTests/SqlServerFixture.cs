using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.IntegrationTests;

[CollectionDefinition("SqlServer", DisableParallelization = true)]
public sealed class SqlServerCollection;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING")))
            Skip =
                "Set METEO_TEST_SQL_CONNECTION_STRING to run against real SQL Server; no substitute provider is used.";
    }
}

public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING")))
            Skip = "Set METEO_TEST_SQL_CONNECTION_STRING to run against real SQL Server.";
    }
}

public sealed class SqlServerFixture : IAsyncLifetime
{
    private string? connectionString;
    private readonly string databaseName = $"MeteoAgregatTests_{Guid.NewGuid():N}";

    public int DatabaseId
    {
        get; private set;
    }

    public string DatabaseName => databaseName;

    public string ConnectionString =>
        connectionString ?? throw new InvalidOperationException("SQL test connection is not configured.");

    public MeteoDbContext CreateContext() =>
        new(
            new DbContextOptionsBuilder<MeteoDbContext>()
                .UseSqlServer(ConnectionString, sql => sql.UseCompatibilityLevel(160).CommandTimeout(10))
                .AddInterceptors(SqlDiagnostics.Instance, SqlConnectionDiagnostics.Instance)
                .AddInterceptors(new CausalSqlInterceptor(new Microsoft.AspNetCore.Http.HttpContextAccessor()))
                .Options
        );

    public async Task InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable("METEO_TEST_SQL_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(configured))
            return;
        var builder = new SqlConnectionStringBuilder(configured)
        {
            InitialCatalog = databaseName,
            ApplicationName = "MeteoTests_" + databaseName[17..],
        };
        connectionString = builder.ConnectionString;
        await using var database = CreateContext();
        await SqlFixtureTrace.Step(databaseName, "fixture", "Migrate", () => database.Database.MigrateAsync());

        if (
            builder.InitialCatalog != databaseName
            || !System.Text.RegularExpressions.Regex.IsMatch(databaseName, "^MeteoAgregatTests_[0-9a-f]{32}$")
        )
            throw new InvalidOperationException("Unexpected fixture database.");
        builder.InitialCatalog = "master";
        await using var admin = new SqlConnection(builder.ConnectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandTimeout = 10;
        command.CommandText = $"ALTER DATABASE [{databaseName}] SET AUTO_CLOSE OFF;";
        await SqlFixtureTrace.Step(databaseName, "fixture", "AutoCloseOff", async () =>
        {
            await command.ExecuteNonQueryAsync();
        });
        await database.Database.OpenConnectionAsync();
        await using var identity = database.Database.GetDbConnection().CreateCommand();
        identity.CommandText = "SELECT database_id, is_auto_close_on FROM sys.databases WHERE database_id=DB_ID()";
        await using var state = await identity.ExecuteReaderAsync();
        if (!await state.ReadAsync() || state.GetBoolean(1))
            throw new InvalidOperationException("Fixture AUTO_CLOSE must be off.");
        DatabaseId = state.GetInt32(0);
        Console.Error.WriteLine(
            $"SQL_FIXTURE database={databaseName} stage=VerifyAutoCloseOff result=ok databaseId={DatabaseId}"
        );
    }

    public async Task DisposeAsync()
    {
        if (connectionString is null)
            return;
        var builder = new SqlConnectionStringBuilder(connectionString);

        if (
            builder.InitialCatalog != databaseName
            || !databaseName.StartsWith("MeteoAgregatTests_", StringComparison.Ordinal)
        )
            throw new InvalidOperationException("Refusing to remove a database not owned by the test fixture.");
        using (var pool = new SqlConnection(connectionString))
            SqlConnection.ClearPool(pool);
        try
        {
            await using var database = CreateContext();
            await SqlFixtureTrace.Step(databaseName, "fixture", "Drop", async () =>
            {
                await database.Database.EnsureDeletedAsync();
            });
        }
        finally
        {
            using (var pool = new SqlConnection(connectionString))
                SqlConnection.ClearPool(pool);
            builder.InitialCatalog = "master";
            using var masterPool = new SqlConnection(builder.ConnectionString);
            SqlConnection.ClearPool(masterPool);
        }
    }
}
