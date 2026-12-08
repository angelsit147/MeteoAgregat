using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MeteoAgregat.Web.Controllers;

[ApiController]
[Route("api/forecasts")]
[EnableRateLimiting("forecasts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
// Контролер видає прогноз підтвердженої локації через публічний HTTP-контракт.
public sealed class ForecastsController(IForecastService forecasts, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ForecastResponse>> Get(
        [FromQuery] Guid locationId,
        CancellationToken cancellationToken
    ) => Ok(ForecastResponse.From(await forecasts.GetAsync(locationId, cancellationToken), clock.GetUtcNow()));
}

public sealed record ForecastLocationResponse(
    Guid LocationId,
    string? Name,
    string? AdminRegion,
    string? Country,
    string? CountryCode,
    decimal Latitude,
    decimal Longitude,
    string TimeZoneId,
    string TimeZoneSource
);

public sealed record ForecastRangeResponse(
    DateOnly LocalStartDate,
    int Days,
    int StepHours,
    DateTimeOffset ReferenceAtUtc,
    DateTimeOffset? FirstExpectedAtUtc,
    DateTimeOffset EndExclusiveUtc
);

public sealed record ForecastPointResponse(
    DateTimeOffset ValidAtUtc,
    DateTimeOffset LocalTimeWithOffset,
    DateOnly LocalDate,
    double? TemperatureC,
    double? FeelsLikeC,
    double? WindSpeedMs,
    double? HumidityPct,
    double? CloudCoverPct,
    double? SeaLevelPressureHpa,
    double? VisibilityM,
    WeatherCondition? Condition,
    bool? IsDay,
    IReadOnlyDictionary<string, ScalarConsensus> Metrics,
    ConditionConsensus ConditionProvenance,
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

public sealed record ForecastResponse(
    ForecastLocationResponse Location,
    ForecastRangeResponse Range,
    DateTimeOffset CollectionStartedAtUtc,
    DateTimeOffset AggregatedAtUtc,
    DateTimeOffset ServedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    bool CacheHit,
    bool CachePersisted,
    string AlgorithmVersion,
    string Status,
    bool ReducedSources,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ForecastProviderSummary> ProviderResults,
    IReadOnlyList<ForecastPointResponse> Points,
    IReadOnlyList<ForecastDay> Days
)
{
    public IReadOnlyList<TodayModelPoint> TodayModel { get; init; } = [];
    public IReadOnlyList<SolarDay> SolarDays { get; init; } = [];
    public IReadOnlyList<DateTimeOffset> TodaySlots { get; init; } = [];

    // HTTP-представлення зберігає походження показників і додає час видачі відповіді.
    public static ForecastResponse From(ForecastPacket p, DateTimeOffset servedAt)
    {
        var l = p.Location.Location;
        return new(
            new(
                p.Location.LocationId,
                l.Name,
                l.AdminRegion,
                l.Country,
                l.CountryCode,
                l.Coordinates.Latitude,
                l.Coordinates.Longitude,
                p.Range.Zone.Id,
                p.Range.Zone.Source
            ),
            new(
                p.Range.LocalStartDate,
                5,
                3,
                p.Range.ReferenceAtUtc,
                p.Range.Slots.Count == 0 ? null : p.Range.Slots[0],
                p.Range.EndExclusiveUtc
            ),
            p.CollectionStartedAtUtc,
            p.AggregatedAtUtc,
            servedAt,
            p.ExpiresAtUtc,
            p.CacheHit,
            p.CachePersisted,
            ForecastPacket.AlgorithmVersion,
            p.Status.ToString().ToLowerInvariant(),
            p.ReducedSources,
            p.Warnings,
            p.ProviderResults,
            p.Points.Select(x => new ForecastPointResponse(
                    x.ValidAtUtc,
                    x.LocalTimeWithOffset,
                    x.LocalDate,
                    x.Metrics[WeatherMetric.Temperature].Value,
                    x.Metrics[WeatherMetric.FeelsLike].Value,
                    x.Metrics[WeatherMetric.WindSpeed].Value,
                    x.Metrics[WeatherMetric.Humidity].Value,
                    x.Metrics[WeatherMetric.CloudCover].Value,
                    x.Metrics[WeatherMetric.SeaLevelPressure].Value,
                    x.Metrics[WeatherMetric.Visibility].Value,
                    x.Condition.Value,
                    x.Condition.IsDay,
                    x.Metrics.ToDictionary(
                        k => char.ToLowerInvariant(k.Key.ToString()[0]) + k.Key.ToString()[1..],
                        v => v.Value
                    ),
                    x.Condition,
                    x.MissingTemperature,
                    x.ReducedSources,
                    x.MissingMetrics
                )
            {
                Precipitation = x.Precipitation,
            })
                .ToArray(),
            p.Days
        )
        {
            TodayModel = p.TodayModel,
            SolarDays = p.SolarDays,
            TodaySlots = TimeAligner.LocalDaySlots(
                p.Range.LocalStartDate,
                TimeZoneInfo.FindSystemTimeZoneById(p.Range.Zone.Id)
            ),
        };
    }
}
