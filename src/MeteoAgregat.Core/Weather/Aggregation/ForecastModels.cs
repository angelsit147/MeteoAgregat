using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.Core.Weather.Aggregation;

public interface IConfirmedLocationReader
{
    Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}

public interface IForecastService
{
    Task<ForecastPacket> GetAsync(Guid locationId, CancellationToken cancellationToken);
}

public enum ForecastError
{
    InvalidLocation,
    NotFound,
    StorageUnavailable,
    Unavailable,
}

public sealed class ForecastException(ForecastError error) : Exception("Forecast operation failed.")
{
    public ForecastError Error { get; } = error;
}

public sealed record ZoneResolution(string Id, string Source, bool IsFallback, bool HasConflict);

public sealed record ForecastGrid(
    ZoneResolution Zone,
    DateOnly LocalStartDate,
    DateTimeOffset ReferenceAtUtc,
    DateTimeOffset EndExclusiveUtc,
    IReadOnlyList<DateTimeOffset> Slots
);

public sealed record MetricInput(
    WeatherProviderId Provider,
    double? Value,
    MetricQuality Quality,
    string? Reason = null
);

public sealed record MetricContribution(
    WeatherProviderId Provider,
    double? Value,
    MetricQuality Quality,
    bool Accepted,
    string? Reason
);

// Результат числової агрегації зберігає прийняті й відхилені внески кожного джерела.
public sealed record ScalarConsensus(
    double? Value,
    IReadOnlyList<WeatherProviderId> SourceIds,
    double? Min,
    double? Max,
    IReadOnlyList<MetricContribution> Contributions
)
{
    public int SourceCount => SourceIds.Count;

    public bool ReducedSources => SourceCount < 3;

    public bool SingleSource => SourceCount == 1;

    public bool Missing => Contributions.Any(x => x.Quality == MetricQuality.Missing);

    public bool Invalid => Contributions.Any(x => x.Quality is MetricQuality.Invalid or MetricQuality.UnknownUnit);

    public bool Incompatible => Contributions.Any(x => x.Quality == MetricQuality.Incompatible);

    public bool LowerBound => Contributions.Any(x => x.Quality == MetricQuality.LowerBound);

    public bool Rejected => Contributions.Any(x => !x.Accepted);
}

public sealed record ConditionInput(
    WeatherProviderId Provider,
    WeatherCondition? Condition,
    MetricQuality Quality,
    double? TemperatureC,
    bool? IsDay,
    MetricQuality DayQuality
);

public sealed record ConditionConsensus(
    WeatherCondition? Value,
    bool? IsDay,
    WeatherProviderId? SelectedProvider,
    IReadOnlyList<WeatherProviderId> SourceIds,
    IReadOnlyList<WeatherProviderId> MissingSourceIds,
    bool Disagreement,
    bool Tie
)
{
    public int SourceCount => SourceIds.Count;
}

public sealed record ConsensusPoint(
    DateTimeOffset ValidAtUtc,
    DateTimeOffset LocalTimeWithOffset,
    DateOnly LocalDate,
    IReadOnlyDictionary<WeatherMetric, ScalarConsensus> Metrics,
    ConditionConsensus Condition,
    bool MissingTemperature,
    bool ReducedSources,
    bool MissingMetrics
)
{
    public PrecipitationChance? Precipitation
    {
        get; init;
    }
}

public sealed record ModelMetric(double? Value, MetricQuality Quality)
{
    public IReadOnlyList<MetricContribution> Contributions { get; init; } = [];

    public IReadOnlyList<WeatherProviderId> SourceIds =>
        Contributions.Where(c => c.Accepted).Select(c => c.Provider).ToArray();

    public int SourceCount => SourceIds.Count;
}

// Модельна точка поточної дати відокремлена від майбутніх прогнозних точок.
public sealed record TodayModelPoint(
    DateTimeOffset ValidAtUtc,
    DateTimeOffset LocalTimeWithOffset,
    WeatherProviderId? Provider,
    double TemperatureC,
    double? FeelsLikeC,
    WeatherCondition? Condition,
    bool? IsDay,
    IReadOnlyDictionary<WeatherMetric, ModelMetric> Metrics,
    PrecipitationChance? Precipitation
)
{
    public ConditionConsensus? ConditionProvenance
    {
        get; init;
    }

    public bool HasMatchingPrecipitationPeriod() =>
        Precipitation is null
        || Precipitation.Provider is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi
            && Precipitation.CoversForecastHour(
                Precipitation.Provider == WeatherProviderId.OpenMeteo ? ValidAtUtc.AddHours(-1) : ValidAtUtc
            );
}

public sealed record ForecastDay(
    DateOnly LocalDate,
    IReadOnlyList<DateTimeOffset> PointTimesUtc,
    DateTimeOffset? FirstAvailableAtUtc,
    double? MinTemperatureC,
    double? MaxTemperatureC,
    int ExpectedPointCount,
    int AvailableTemperatureCount,
    bool PartialCoverage
)
{
    public string TemperatureExtremaScope => "available3HourSlots";
}

public sealed record ForecastProviderSummary(
    WeatherProviderId Provider,
    ProviderStatus Status,
    ProviderFailure Failure,
    int? HttpStatusCode,
    DateTimeOffset? RetryAtUtc,
    bool ForecastAvailable,
    int PointCount,
    DateTimeOffset? FirstAtUtc,
    DateTimeOffset? LastAtUtc,
    ForecastSourceMetadata? Source,
    ProviderCapabilities? Capabilities,
    IReadOnlyDictionary<string, int> Warnings,
    IReadOnlyList<ForecastPeriod> Periods,
    string? ExclusionReason = null
);

public sealed record ForecastPacket(
    LocationRef Location,
    ForecastGrid Range,
    DateTimeOffset CollectionStartedAtUtc,
    DateTimeOffset AggregatedAtUtc,
    ForecastStatus Status,
    bool ReducedSources,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ForecastProviderSummary> ProviderResults,
    IReadOnlyList<ConsensusPoint> Points,
    IReadOnlyList<ForecastDay> Days
)
{
    // Версія алгоритму розрізняє несумісні структури прогнозу та ключі проміжного сховища.
    public const string AlgorithmVersion = "median-utc3h-v4";

    public IReadOnlyList<TodayModelPoint> TodayModel { get; init; } = [];
    public IReadOnlyList<SolarDay> SolarDays { get; init; } = [];
    public DateTimeOffset? ExpiresAtUtc
    {
        get; init;
    }
    public bool CacheHit
    {
        get; init;
    }
    public bool CachePersisted
    {
        get; init;
    }
}
