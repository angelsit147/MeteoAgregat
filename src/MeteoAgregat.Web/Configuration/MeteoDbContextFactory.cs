using MeteoAgregat.Infrastructure.Configuration;
using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MeteoAgregat.Web.Configuration;

// Локальні EF-інструменти створюють контекст із User Secrets та змінних середовища.
public sealed class MeteoDbContextFactory : IDesignTimeDbContextFactory<MeteoDbContext>
{
    public MeteoDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .Build();
        var connection = configuration.GetConnectionString("MeteoAgregat");
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException(
                "Задайте ConnectionStrings:MeteoAgregat через User Secrets або ConnectionStrings__MeteoAgregat через середовище."
            );
        var validation = new DatabaseOptionsValidator().Validate(null, new()
        {
            ConnectionString = connection
        });
        if (validation.Failed)
            throw new InvalidOperationException(validation.FailureMessage);
        return new(
            new DbContextOptionsBuilder<MeteoDbContext>()
                .UseSqlServer(connection, sql => sql.UseCompatibilityLevel(160).CommandTimeout(5))
                .Options
        );
    }
}
