using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeteoAgregat.Infrastructure.Persistence.Configurations;

// SQL-модель пакета контролює унікальність ключа, метадані та межі строку актуальності.
internal sealed class SnapshotConfiguration : IEntityTypeConfiguration<ForecastSnapshot>
{
    public void Configure(EntityTypeBuilder<ForecastSnapshot> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.CacheKey).HasMaxLength(400).IsRequired();
        b.HasIndex(x => x.CacheKey).IsUnique();
        b.HasIndex(x => x.ExpiresAtUtc);
        b.Property(x => x.Latitude).HasPrecision(7, 4);
        b.Property(x => x.Longitude).HasPrecision(7, 4);
        b.Property(x => x.TimeZoneId).HasMaxLength(100).IsRequired();
        b.Property(x => x.AlgorithmVersion).HasMaxLength(32).IsRequired();
        b.Property(x => x.ProviderConfigVersion).HasMaxLength(32).IsRequired();
        b.Property(x => x.CoverageJson).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.ProvenanceJson).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasMany(x => x.Points).WithOne().HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Cascade);
        b.ToTable("ForecastSnapshots", t =>
        {
            t.HasCheckConstraint(
                "CK_Snapshots_Coordinates",
                "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180"
            );
            t.HasCheckConstraint("CK_Snapshots_Status", "[Status] BETWEEN 0 AND 2");
            t.HasCheckConstraint(
                "CK_Snapshots_Expiry",
                "[AggregatedAtUtc] >= [CollectionStartedAtUtc] AND [ExpiresAtUtc] > [AggregatedAtUtc] AND [ExpiresAtUtc] <= DATEADD(minute, 60, [CollectionStartedAtUtc])"
            );
            t.HasCheckConstraint(
                "CK_Snapshots_Metadata",
                "ISJSON([CoverageJson]) = 1 AND ISJSON([ProvenanceJson]) = 1"
            );
            t.HasCheckConstraint(
                "CK_Snapshots_Key",
                "LEN([CacheKey]) > 0 AND LEN([TimeZoneId]) > 0 AND LEN([AlgorithmVersion]) > 0 AND LEN([ProviderConfigVersion]) > 0"
            );
        });
    }
}

// Точки пакета мають унікальні часові мітки та nullable-показники з фізичними межами.
internal sealed class PointConfiguration : IEntityTypeConfiguration<ForecastPoint>
{
    public void Configure(EntityTypeBuilder<ForecastPoint> b)
    {
        b.HasKey(x => new { x.SnapshotId, x.ValidAtUtc });
        b.Property(x => x.ProvenanceJson).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.QualityFlagsJson).HasColumnType("nvarchar(max)").IsRequired();
        b.ToTable("ForecastPoints", t =>
        {
            t.HasCheckConstraint(
                "CK_Points_Metadata",
                "ISJSON([ProvenanceJson]) = 1 AND ISJSON([QualityFlagsJson]) = 1"
            );
            t.HasCheckConstraint(
                "CK_Points_Temperature",
                "[TemperatureC] IS NULL OR [TemperatureC] BETWEEN -100 AND 70"
            );
            t.HasCheckConstraint("CK_Points_FeelsLike", "[FeelsLikeC] IS NULL OR [FeelsLikeC] BETWEEN -130 AND 100");
            t.HasCheckConstraint("CK_Points_Wind", "[WindSpeedMs] IS NULL OR [WindSpeedMs] BETWEEN 0 AND 150");
            t.HasCheckConstraint("CK_Points_Humidity", "[HumidityPct] IS NULL OR [HumidityPct] BETWEEN 0 AND 100");
            t.HasCheckConstraint("CK_Points_Clouds", "[CloudCoverPct] IS NULL OR [CloudCoverPct] BETWEEN 0 AND 100");
            t.HasCheckConstraint(
                "CK_Points_Pressure",
                "[SeaLevelPressureHpa] IS NULL OR [SeaLevelPressureHpa] BETWEEN 800 AND 1100"
            );
            t.HasCheckConstraint("CK_Points_Visibility", "[VisibilityM] IS NULL OR [VisibilityM] BETWEEN 0 AND 200000");
            t.HasCheckConstraint("CK_Points_Condition", "[Condition] IS NULL OR [Condition] BETWEEN 0 AND 8");
        });
    }
}

// Кеш відповіді джерела розрізняє версію API, координати й висоту та перевіряє метадані.
internal sealed class ProviderCacheConfiguration : IEntityTypeConfiguration<ProviderResponseCache>
{
    public void Configure(EntityTypeBuilder<ProviderResponseCache> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.ProviderId).HasMaxLength(32).IsRequired();
        b.Property(x => x.EndpointVersion).HasMaxLength(32).IsRequired();
        b.Property(x => x.CoordinateKey).HasMaxLength(40).IsRequired();
        b.Property(x => x.AltitudeKey).HasMaxLength(16).IsRequired();
        b.Property(x => x.BodySchemaVersion).HasMaxLength(32).IsRequired();
        b.Property(x => x.LastModifiedHeader).HasMaxLength(128);
        b.Property(x => x.BodyJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.LastFailure).HasMaxLength(32);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new
        {
            x.ProviderId,
            x.EndpointVersion,
            x.CoordinateKey,
            x.AltitudeKey,
        })
            .IsUnique();
        b.HasIndex(x => x.HttpExpiresAtUtc);
        b.HasIndex(x => x.LastAccessedAtUtc);
        b.ToTable("ProviderResponses", t =>
        {
            t.HasCheckConstraint("CK_ProviderResponses_Body", "ISJSON([BodyJson]) = 1");
            t.HasCheckConstraint("CK_ProviderResponses_Size", "DATALENGTH([BodyJson]) <= 4194304");
            t.HasCheckConstraint(
                "CK_ProviderResponses_Time",
                "([FreshUntilUtc] IS NULL OR [HttpExpiresAtUtc] IS NULL OR [FreshUntilUtc] <= [HttpExpiresAtUtc]) AND ([ValidatedAtUtc] IS NULL OR [DownloadedAtUtc] IS NULL OR [ValidatedAtUtc] >= [DownloadedAtUtc]) AND ([ResponseAgeSeconds] IS NULL OR [ResponseAgeSeconds] >= 0)"
            );
            t.HasCheckConstraint(
                "CK_ProviderResponses_Key",
                "LEN([ProviderId]) > 0 AND LEN([EndpointVersion]) > 0 AND LEN([CoordinateKey]) > 0 AND LEN([AltitudeKey]) > 0 AND LEN([BodySchemaVersion]) > 0"
            );
        });
    }
}
