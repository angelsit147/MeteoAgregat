using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.Infrastructure.Persistence.Entities;

// Знімок поєднує ключ, версії, строк і дочірні точки збереженого консенсусного прогнозу.
public sealed class ForecastSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CacheKey { get; set; } = string.Empty;
    public decimal Latitude
    {
        get; set;
    }
    public decimal Longitude
    {
        get; set;
    }
    public string TimeZoneId { get; set; } = string.Empty;
    public DateOnly LocalStartDate
    {
        get; set;
    }
    public string AlgorithmVersion { get; set; } = string.Empty;
    public string ProviderConfigVersion { get; set; } = string.Empty;
    public DateTimeOffset CollectionStartedAtUtc
    {
        get; set;
    }
    public DateTimeOffset AggregatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset ExpiresAtUtc
    {
        get; set;
    }
    public ForecastStatus Status
    {
        get; set;
    }
    public string CoverageJson { get; set; } = "{}";
    public string ProvenanceJson { get; set; } = "{}";
    public byte[] RowVersion { get; set; } = [];
    public ICollection<ForecastPoint> Points { get; set; } = [];
}

public sealed class ForecastPoint
{
    public Guid SnapshotId
    {
        get; set;
    }
    public DateTimeOffset ValidAtUtc
    {
        get; set;
    }
    public double? TemperatureC
    {
        get; set;
    }
    public double? FeelsLikeC
    {
        get; set;
    }
    public double? WindSpeedMs
    {
        get; set;
    }
    public double? HumidityPct
    {
        get; set;
    }
    public double? CloudCoverPct
    {
        get; set;
    }
    public double? SeaLevelPressureHpa
    {
        get; set;
    }
    public double? VisibilityM
    {
        get; set;
    }
    public WeatherCondition? Condition
    {
        get; set;
    }
    public bool? IsDay
    {
        get; set;
    }
    public string ProvenanceJson { get; set; } = "{}";
    public string QualityFlagsJson { get; set; } = "[]";
}
