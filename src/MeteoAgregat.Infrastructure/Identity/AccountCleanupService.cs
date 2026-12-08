using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Identity;

// Фонова служба очищує прострочені сеанси й стани відновлення з власною областю БД.
public sealed class AccountCleanupService(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<AccountOptions> options,
    ILogger<AccountCleanupService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(5), clock, stoppingToken);
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
                var now = clock.GetUtcNow();
                var idle = now - options.Value.IdleLimit(false);
                var rememberedIdle = now - options.Value.IdleLimit(true);
                var expired = db.AuthTickets.Where(x =>
                    x.AbsoluteExpiresAtUtc <= now || x.LastActivityAtUtc <= (x.IsPersistent ? rememberedIdle : idle)
                );
                // Прострочені сеанси й стани відновлення видаляються обмеженими порціями.
                var tickets = await expired.Select(x => x.KeyHash).Take(128).ToArrayAsync(stoppingToken);
                await expired.Where(x => tickets.Contains(x.KeyHash)).ExecuteDeleteAsync(stoppingToken);
                var resets = await db
                    .PasswordResetStates.Where(x => x.ExpiresAtUtc <= now)
                    .Select(x => x.TokenDigest)
                    .Take(128)
                    .ToArrayAsync(stoppingToken);
                await db
                    .PasswordResetStates.Where(x => resets.Contains(x.TokenDigest) && x.ExpiresAtUtc <= now)
                    .ExecuteDeleteAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e) when (e is SqlException or InvalidOperationException)
            {
                logger.LogWarning("Expired account state cleanup deferred.");
            }
        }
    }
}
