using MeteoAgregat.Infrastructure.Configuration;
using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Web.Health;

// Готовність БД перевіряється в окремому часовому бюджеті без розкриття деталей помилки.
public sealed class DatabaseReadinessCheck(MeteoDbContext database, IOptions<DatabaseOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(options.Value.ConnectionString))
            return HealthCheckResult.Unhealthy("Database configuration is missing.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.HealthTimeoutSeconds));
        try
        {
            if (!await database.Database.CanConnectAsync(timeout.Token))
                return HealthCheckResult.Unhealthy("Database is unavailable.");
            // Готовність вимагає доступної БД і застосування всіх наявних міграцій.
            var pending = await database.Database.GetPendingMigrationsAsync(timeout.Token);
            return pending.Any()
                ? HealthCheckResult.Unhealthy("Database migrations are pending.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return HealthCheckResult.Unhealthy("Database is unavailable.");
        }
    }
}
