using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeteoAgregat.Infrastructure.Persistence.Configurations;

// Модель користувача доповнює Identity унікальністю пошти та версією прийнятих умов.
internal sealed class UserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.Property(x => x.DisplayName).HasMaxLength(80).IsRequired();
        b.Property(x => x.Email).HasMaxLength(254).IsRequired();
        b.Property(x => x.NormalizedEmail).HasMaxLength(254).IsRequired();
        b.Property(x => x.TermsVersion).HasMaxLength(32).IsRequired();
        b.HasIndex(x => x.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
        b.ToTable("AspNetUsers", t =>
        {
            t.HasCheckConstraint("CK_Users_DisplayName", "LEN([DisplayName]) BETWEEN 1 AND 80");
            t.HasCheckConstraint("CK_Users_TermsVersion", "LEN([TermsVersion]) > 0");
        });
    }
}

// Налаштування контролюють версію рядка; видалення профілю не видаляє спільну локацію.
internal sealed class SettingsConfiguration : IEntityTypeConfiguration<UserSettings>
{
    public void Configure(EntityTypeBuilder<UserSettings> b)
    {
        b.HasKey(x => x.UserId);
        b.Property(x => x.TemperatureUnit).HasConversion<string>().HasMaxLength(1).IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<ApplicationUser>()
            .WithOne()
            .HasForeignKey<UserSettings>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Location>().WithMany().HasForeignKey(x => x.DefaultLocationId).OnDelete(DeleteBehavior.NoAction);
        b.ToTable("UserSettings", t => t.HasCheckConstraint("CK_Settings_Unit", "[TemperatureUnit] IN ('C','F')"));
    }
}

// Складений ключ унеможливлює повторне збереження локації одним користувачем.
internal sealed class FavoriteConfiguration : IEntityTypeConfiguration<FavoriteLocation>
{
    public void Configure(EntityTypeBuilder<FavoriteLocation> b)
    {
        b.HasKey(x => new { x.UserId, x.LocationId });
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.NoAction);
    }
}

// Окремі індекси узгоджують ідентичність локації за джерелом або лише за координатами.
internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.GeocodingProvider).HasMaxLength(32);
        b.Property(x => x.ExternalId).HasMaxLength(128);
        b.Property(x => x.CoordinateKey).HasMaxLength(40).IsRequired();
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.AdminRegion).HasMaxLength(200);
        b.Property(x => x.CountryCode).HasMaxLength(2);
        b.Property(x => x.Country).HasMaxLength(200);
        b.Property(x => x.TimeZoneId).HasMaxLength(100);
        b.Property(x => x.TimeZoneSource).HasMaxLength(32);
        b.Property(x => x.Latitude).HasPrecision(7, 4);
        b.Property(x => x.Longitude).HasPrecision(7, 4);
        b.HasIndex(x => new { x.GeocodingProvider, x.ExternalId })
            .IsUnique()
            .HasFilter("[GeocodingProvider] IS NOT NULL AND [ExternalId] IS NOT NULL");
        b.HasIndex(x => x.CoordinateKey).IsUnique().HasFilter("[GeocodingProvider] IS NULL AND [ExternalId] IS NULL");
        b.ToTable("Locations", t =>
        {
            t.HasCheckConstraint(
                "CK_Locations_Coordinates",
                "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180"
            );
            t.HasCheckConstraint(
                "CK_Locations_Identity",
                "([GeocodingProvider] IS NULL AND [ExternalId] IS NULL) OR (LEN([GeocodingProvider]) > 0 AND LEN([ExternalId]) > 0 AND [GeocodingProvider] IS NOT NULL AND [ExternalId] IS NOT NULL)"
            );
            t.HasCheckConstraint("CK_Locations_CoordinateKey", "LEN([CoordinateKey]) > 0");
        });
    }
}
