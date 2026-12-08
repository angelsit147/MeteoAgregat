using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.Infrastructure.Persistence;

// Єдиний EF-контекст об’єднує Identity, персональні дані та погодні сховища.
public sealed class MeteoDbContext(DbContextOptions<MeteoDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Location> Locations => Set<Location>();

    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    public DbSet<FavoriteLocation> FavoriteLocations => Set<FavoriteLocation>();

    public DbSet<ForecastSnapshot> ForecastSnapshots => Set<ForecastSnapshot>();

    public DbSet<ForecastPoint> ForecastPoints => Set<ForecastPoint>();

    public DbSet<AuthTicket> AuthTickets => Set<AuthTicket>();

    public DbSet<PasswordResetState> PasswordResetStates => Set<PasswordResetState>();

    public DbSet<ProviderResponseCache> ProviderResponses => Set<ProviderResponseCache>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        // Конфігурації сутностей доповнюють базову модель Identity індексами й обмеженнями.
        builder.ApplyConfigurationsFromAssembly(typeof(MeteoDbContext).Assembly);
    }
}
