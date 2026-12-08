using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.Core.Weather;

public enum WeatherProviderId
{
    OpenMeteo = 0,
    OpenWeather = 1,
    MetNorway = 2,
    WeatherApi = 3,
}

public enum ProviderStatus
{
    Success,
    Partial,
    NotConfigured,
    Failed,
    Cancelled,
}

public enum ProviderFailure
{
    None,
    NotConfigured,
    InvalidRequest,
    Unauthorized,
    Forbidden,
    RateLimited,
    UpstreamUnavailable,
    NetworkError,
    Timeout,
    Cancelled,
    InvalidPayload,
    ResponseTooLarge,
    NoUsableData,
    CacheUnavailable,
    CacheProtocolError,
    CacheRecoveryRequired,
    CacheCapacity,
    Busy,
    QuotaExceeded,
    PlanRestricted,
    RefreshDeferred,
}

public enum WeatherMetric
{
    Temperature,
    FeelsLike,
    WindSpeed,
    Humidity,
    CloudCover,
    SeaLevelPressure,
    Visibility,
    Condition,
    IsDay,
}

public enum MetricQuality
{
    Available,
    Missing,
    Invalid,
    Unsupported,
    UnknownUnit,
    LowerBound,
    Incompatible,
}

public enum WeatherTransport
{
    Download,
    SqlCache,
    MemoryCache,
    Revalidated,
}

public enum PrecipitationEvent
{
    AnyPrecipitation,
    Rain,
}

public sealed record PrecipitationChance(
    WeatherProviderId Provider,
    PrecipitationEvent Event,
    double? Percent,
    MetricQuality Quality,
    DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc
)
{
    // Період опадів має точно відповідати годині та підтримуваній парі джерело–подія.
    public bool CoversForecastHour(DateTimeOffset at) =>
        Quality == MetricQuality.Available
        && Percent is >= 0 and <= 100
        && StartAtUtc is { Offset.Ticks: 0 }
        && EndAtUtc is { Offset.Ticks: 0 }
        && StartAtUtc == at
        && EndAtUtc == at.AddHours(1)
        && (Provider, Event)
            is
                (WeatherProviderId.OpenMeteo, PrecipitationEvent.AnyPrecipitation)
                or
                (WeatherProviderId.WeatherApi, PrecipitationEvent.Rain);
}

public sealed record WeatherRequest(Coordinates Coordinates, int? AltitudeMeters = null);

public sealed record ProviderCapabilities(
    IReadOnlySet<WeatherMetric> InstantMetrics,
    bool PeriodConditions,
    bool IanaTimeZone,
    int NominalHorizonDays,
    string NativeResolution,
    string Attribution,
    string AttributionUrl,
    string? LicenseUrl = null,
    string? TermsUrl = null,
    int? MaxForecastCacheMinutes = null,
    string? UsageNotes = null,
    IReadOnlySet<WeatherMetric>? OptionalInstantMetrics = null
);

// Метадані розділяють час завантаження, перевірки, актуальності та дозволеного повтору.
public sealed record ForecastSourceMetadata(
    DateTimeOffset DownloadedAtUtc,
    DateTimeOffset ValidatedAtUtc,
    DateTimeOffset? ProviderIssuedAtUtc,
    DateTimeOffset? HttpExpiresAtUtc,
    string? LastModifiedHeader,
    WeatherTransport Transport,
    int? HttpStatusCode,
    bool CachePersisted = true,
    DateTimeOffset? ResponseExpiresAtUtc = null,
    DateTimeOffset? ResponseDateAtUtc = null,
    int? ResponseAgeSeconds = null,
    DateTimeOffset? NextAllowedRequestAtUtc = null
);

public sealed record NormalizedForecastPoint(
    DateTimeOffset ValidAtUtc,
    double? TemperatureC,
    double? FeelsLikeC,
    double? WindSpeedMs,
    double? HumidityPct,
    double? CloudCoverPct,
    double? SeaLevelPressureHpa,
    double? VisibilityM,
    WeatherCondition? Condition,
    bool? IsDay,
    string? ProviderConditionCode,
    IReadOnlyDictionary<WeatherMetric, MetricQuality> Quality,
    string? PressureSource = null
)
{
    public PrecipitationChance? Precipitation
    {
        get; init;
    }
}

public sealed record ForecastPeriod(
    DateTimeOffset StartAtUtc,
    DateTimeOffset EndAtUtc,
    WeatherCondition? Condition,
    bool? IsDay,
    string? ProviderConditionCode,
    MetricQuality Quality
);

public sealed record NormalizedForecast(
    WeatherProviderId Provider,
    Coordinates RequestedCoordinates,
    Coordinates? GridCoordinates,
    string? TimeZoneId,
    ForecastSourceMetadata Source,
    ProviderCapabilities Capabilities,
    IReadOnlyList<NormalizedForecastPoint> Points,
    IReadOnlyList<ForecastPeriod> Periods,
    IReadOnlyDictionary<string, int> Warnings,
    int? RequestedAltitudeMeters = null
)
{
    public IReadOnlyList<SolarDay> SolarDays { get; init; } = [];
    public IReadOnlyList<DateTimeOffset> DuplicateTimes { get; init; } = [];
}

public sealed record SolarDay(
    DateOnly LocalDate,
    DateTimeOffset? SunriseAtUtc,
    DateTimeOffset? SunsetAtUtc,
    WeatherProviderId Provider,
    Coordinates Coordinates,
    string TimeZoneId
)
{
    // Астрономічні мітки звіряються з місцевою датою, часовою зоною та порядком подій.
    public bool IsValid()
    {
        if (
            Provider is not (WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi)
            || IanaTimeZone.Validate(TimeZoneId) is null
        )
            return false;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        bool Valid(DateTimeOffset? at) =>
            at is null
            || at.Value.Offset == TimeSpan.Zero
                && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at.Value, zone).DateTime) == LocalDate;
        return Valid(SunriseAtUtc)
            && Valid(SunsetAtUtc)
            && (SunriseAtUtc is null || SunsetAtUtc is null || SunriseAtUtc < SunsetAtUtc);
    }
}

public sealed record ProviderResult(
    WeatherProviderId Provider,
    ProviderStatus Status,
    ProviderFailure Failure,
    NormalizedForecast? Forecast = null,
    int? HttpStatusCode = null,
    DateTimeOffset? RetryAtUtc = null
)
{
    public bool IsSuccess => Status is ProviderStatus.Success or ProviderStatus.Partial;

    public static ProviderResult Fail(
        WeatherProviderId id,
        ProviderFailure failure,
        int? status = null,
        DateTimeOffset? retryAt = null
    ) =>
        new(
            id,
            failure == ProviderFailure.Cancelled ? ProviderStatus.Cancelled : ProviderStatus.Failed,
            failure,
            HttpStatusCode: status,
            RetryAtUtc: retryAt
        );
}

// Спільний контракт адаптерів повертає нормалізовані дані або типізовану відмову.
public interface IWeatherProvider
{
    WeatherProviderId Id
    {
        get;
    }

    ProviderCapabilities Capabilities
    {
        get;
    }

    Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken);
}
