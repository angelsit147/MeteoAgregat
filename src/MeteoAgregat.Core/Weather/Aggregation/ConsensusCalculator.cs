using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.Core.Weather.Aggregation;

// Агрегатор формує узгоджений прогноз із нормалізованих даних без зовнішніх операцій.
public sealed class ConsensusCalculator(
    WeatherNormalizer normalizer,
    WeatherConditionVoting voting
)
{
    public static readonly IReadOnlyList<WeatherMetric> ScalarMetrics = Array.AsReadOnly(
        new[]
        {
            WeatherMetric.Temperature,
            WeatherMetric.FeelsLike,
            WeatherMetric.WindSpeed,
            WeatherMetric.Humidity,
            WeatherMetric.CloudCover,
            WeatherMetric.SeaLevelPressure,
            WeatherMetric.Visibility,
        }
    );

    // Медіана обчислюється з придатних внесків з урахуванням повторів одного джерела.
    public ScalarConsensus CalculateMetric(WeatherMetric metric, IEnumerable<MetricInput> inputs)
    {
        if (!ScalarMetrics.Contains(metric))
            throw new ArgumentOutOfRangeException(nameof(metric));
        var contributions = new List<MetricContribution>();
        foreach (var group in inputs.GroupBy(x => x.Provider).OrderBy(g => g.Key))
        {
            var values = group.Distinct().ToArray();
            if (values.Length != 1)
            {
                contributions.Add(new(group.Key, null, MetricQuality.Invalid, false, "duplicate_conflict"));
                continue;
            }

            var input = values[0];
            var q = input.Quality;
            var canonical = normalizer.Normalize(input.Value, metric, Unit(metric));
            var accepted = q == MetricQuality.Available && canonical.Quality == MetricQuality.Available;
            if (
                q == MetricQuality.Available
                || q == MetricQuality.LowerBound && canonical.Quality != MetricQuality.Available
            )
                q = canonical.Quality;
            var retained =
                (accepted || q == MetricQuality.LowerBound && metric == WeatherMetric.Visibility)
                    ? canonical.Value
                    : null;
            contributions.Add(
                new(input.Provider, retained, q, accepted, accepted ? null : input.Reason ?? q.ToString())
            );
        }

        // До медіани входять лише прийняті значення з незалежним обліком джерел.
        var eligible = contributions.Where(x => x.Accepted).ToArray();
        var sorted = eligible.Select(x => x.Value!.Value).Order().ToArray();
        // Для парної кількості значень медіаною є середнє двох центральних елементів.
        double? median =
            sorted.Length == 0 ? null
            : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2]
            : MeanPair(sorted[sorted.Length / 2 - 1], sorted[sorted.Length / 2]);
        return new(
            median,
            eligible.Select(x => x.Provider).ToArray(),
            sorted.Length == 0 ? null : sorted[0],
            sorted.Length == 0 ? null : sorted[^1],
            contributions.AsReadOnly()
        );
    }

    // Для спільної сітки формуються числові показники, погодні категорії та добові зведення.
    public ForecastPacket Calculate(
        LocationRef location,
        IReadOnlyList<ProviderResult> results,
        DateTimeOffset collectionStarted,
        DateTimeOffset aggregatedAt
    )
    {
        if (results.Select(r => r.Provider).Distinct().Count() != results.Count)
            throw new InvalidOperationException("Duplicate provider results.");
        var grid = TimeAligner.CreateGrid(location, results, aggregatedAt);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(grid.Zone.Id);
        // Непридатні відповіді відсіюються за ідентичністю джерела, координатами й актуальністю.
        string? Exclusion(ProviderResult r) =>
            !r.IsSuccess ? "provider_failed"
            : r.Forecast is not { } f ? "missing_forecast"
            : f.Provider != r.Provider ? "provider_identity_mismatch"
            : f.RequestedCoordinates != location.Location.Coordinates ? "coordinate_mismatch"
            : f.Source.DownloadedAtUtc > f.Source.ValidatedAtUtc || f.Source.ValidatedAtUtc > aggregatedAt
                ? "invalid_source_time"
            : (
                r.Provider == WeatherProviderId.MetNorway
                || f.Source.Transport
                    is WeatherTransport.SqlCache
                        or WeatherTransport.MemoryCache
                        or WeatherTransport.Revalidated
            )
            && f.Source.HttpExpiresAtUtc <= aggregatedAt
                ? "source_expired"
            : null;
        var usable = results.Where(r => Exclusion(r) is null).ToArray();
        // Часове узгодження використовує точні UTC-мітки без заповнення пропущених годин.
        var indexes = usable.ToDictionary(
            r => r.Provider,
            r => r.Forecast!.Points.GroupBy(p => p.ValidAtUtc).ToDictionary(g => g.Key, g => g.ToArray())
        );
        NormalizedForecastPoint? UniqueAt(WeatherProviderId provider, DateTimeOffset at) =>
            indexes.GetValueOrDefault(provider)?.GetValueOrDefault(at) is [var point] ? point : null;
        // Імовірність опадів вибирається за пріоритетом джерел і межами погодинного періоду.
        PrecipitationChance? ProbabilityAt(DateTimeOffset at)
        {
            var precipitation = UniqueAt(WeatherProviderId.OpenMeteo, at.AddHours(1))?.Precipitation;
            if (precipitation is { Provider: WeatherProviderId.OpenMeteo } && precipitation.CoversForecastHour(at))
                return precipitation;
            var rain = UniqueAt(WeatherProviderId.WeatherApi, at)?.Precipitation;
            return rain is { Provider: WeatherProviderId.WeatherApi } && rain.CoversForecastHour(at) ? rain : null;
        }

        var points = new List<ConsensusPoint>();
        foreach (var at in grid.Slots)
        {
            NormalizedForecastPoint[] At(ProviderResult r) =>
                indexes.TryGetValue(r.Provider, out var index) && index.TryGetValue(at, out var rows) ? rows : [];
            var metrics = ScalarMetrics.ToDictionary(
                m => m,
                m =>
                    CalculateMetric(
                        m,
                        results.SelectMany(r =>
                        {
                            var rows = At(r);
                            var supported = r.Forecast?.Capabilities.InstantMetrics.Contains(m) != false;
                            var reason =
                                !indexes.ContainsKey(r.Provider) ? "provider_unavailable"
                                : !supported ? "Unsupported"
                                : r.Forecast!.Points.Count == 0 ? "no_points"
                                : at < r.Forecast.Points.Min(p => p.ValidAtUtc)
                                || at > r.Forecast.Points.Max(p => p.ValidAtUtc)
                                    ? "outside_provider_coverage"
                                : "resolution_gap";
                            return rows.Length == 0
                                ? new[]
                                {
                                    new MetricInput(
                                        r.Provider,
                                        null,
                                        supported ? MetricQuality.Missing : MetricQuality.Unsupported,
                                        reason
                                    ),
                                }
                                : rows.Select(p => new MetricInput(
                                    r.Provider,
                                    Scalar(p, m),
                                    p.Quality.GetValueOrDefault(m, MetricQuality.Missing)
                                ));
                        })
                    )
            );
            var condition = voting.Vote(
                results.SelectMany(r =>
                    At(r).Length == 0
                        ? new[]
                        {
                            new ConditionInput(
                                r.Provider,
                                null,
                                MetricQuality.Missing,
                                null,
                                null,
                                MetricQuality.Missing
                            ),
                        }
                        : At(r)
                            .Select(p => new ConditionInput(
                                r.Provider,
                                p.Condition,
                                p.Quality.GetValueOrDefault(WeatherMetric.Condition, MetricQuality.Missing),
                                metrics[WeatherMetric.Temperature]
                                    .Contributions.FirstOrDefault(x => x.Provider == r.Provider && x.Accepted)
                                    ?.Value,
                                p.IsDay,
                                p.Quality.GetValueOrDefault(WeatherMetric.IsDay, MetricQuality.Missing)
                            ))
                ),
                metrics[WeatherMetric.Temperature].Value
            );
            var local = TimeZoneInfo.ConvertTime(at, zone);
            points.Add(
                new(
                    at,
                    local,
                    DateOnly.FromDateTime(local.DateTime),
                    metrics,
                    condition,
                    metrics[WeatherMetric.Temperature].Value is null,
                    metrics[WeatherMetric.Temperature].ReducedSources,
                    metrics.Values.Any(m => m.Value is null) || condition.Value is null || condition.IsDay is null
                )
                {
                    Precipitation = ProbabilityAt(at),
                }
            );
        }

        // Неповнота даних і зменшення кількості джерел позначаються окремими попередженнями.
        var warnings = new List<string>();
        if (grid.Zone.IsFallback)
            warnings.Add("timezone_utc_fallback");
        if (grid.Zone.HasConflict)
            warnings.Add("timezone_conflict");
        if (location.Location.TimeZoneId is not null && IanaTimeZone.Validate(location.Location.TimeZoneId) is null)
            warnings.Add("location_timezone_invalid");
        if (usable.Length != results.Count)
            warnings.Add("provider_unavailable");
        if (results.Any(r => r.Status == ProviderStatus.Partial))
            warnings.Add("provider_partial");
        if (points.Any(p => p.MissingTemperature))
            warnings.Add("missing_temperature_slots");
        if (points.Any(p => p.ReducedSources))
            warnings.Add("reduced_temperature_sources");
        if (points.Any(p => p.Metrics.Values.Any(m => m.ReducedSources)))
            warnings.Add("reduced_metric_sources");
        if (points.Any(p => p.MissingMetrics))
            warnings.Add("missing_metrics");
        if (points.Any(p => p.Condition.Disagreement))
            warnings.Add("condition_disagreement");
        if (points.Any(p => p.Condition.Tie))
            warnings.Add("condition_tie");
        var partial =
            points.Any(p => p.MissingTemperature || p.MissingMetrics) || grid.Zone.IsFallback || grid.Zone.HasConflict;
        var degraded =
            points.Any(p => p.ReducedSources || p.Metrics.Values.Any(m => m.ReducedSources))
            || usable.Length != results.Count;
        var days = Enumerable
            .Range(0, 5)
            .Select(d =>
            {
                var date = grid.LocalStartDate.AddDays(d);
                var rows = points.Where(p => p.LocalDate == date).ToArray();
                var temperatures = rows.Select(p => p.Metrics[WeatherMetric.Temperature].Value)
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToArray();
                var elapsed =
                    date == grid.LocalStartDate
                    && TimeZoneInfo.ConvertTime(grid.ReferenceAtUtc, zone).TimeOfDay > TimeSpan.Zero;
                return new ForecastDay(
                    date,
                    rows.Select(p => p.ValidAtUtc).ToArray(),
                    rows.FirstOrDefault(p => !p.MissingTemperature)?.ValidAtUtc,
                    temperatures.Length == 0 ? null : temperatures.Min(),
                    temperatures.Length == 0 ? null : temperatures.Max(),
                    rows.Length,
                    temperatures.Length,
                    elapsed || rows.Length == 0 || rows.Any(p => p.MissingMetrics || p.MissingTemperature)
                );
            })
            .ToArray();
        var summaries = results
            .OrderBy(r => r.Provider)
            .Select(r =>
            {
                var f = r.Forecast;
                return new ForecastProviderSummary(
                    r.Provider,
                    r.Status,
                    r.Failure,
                    r.HttpStatusCode,
                    r.RetryAtUtc,
                    indexes.ContainsKey(r.Provider),
                    f?.Points.Count ?? 0,
                    f?.Points.MinBy(p => p.ValidAtUtc)?.ValidAtUtc,
                    f?.Points.MaxBy(p => p.ValidAtUtc)?.ValidAtUtc,
                    f?.Source,
                    f?.Capabilities,
                    f?.Warnings ?? new Dictionary<string, int>(),
                    indexes.ContainsKey(r.Provider)
                        ? f!
                            .Periods.Where(p => p.EndAtUtc > grid.ReferenceAtUtc && p.StartAtUtc < grid.EndExclusiveUtc)
                            .ToArray()
                        : [],
                    Exclusion(r)
                );
            })
            .ToArray();
        return new(
            location,
            grid,
            collectionStarted,
            aggregatedAt,
            partial ? ForecastStatus.Partial
                : degraded ? ForecastStatus.Degraded
                : ForecastStatus.Complete,
            points.Any(p => p.ReducedSources),
            warnings.AsReadOnly(),
            summaries,
            points.AsReadOnly(),
            days
        )
        {
            TodayModel = TodayModels(grid, zone, usable),
            SolarDays = SolarDays(grid, location, usable),
        };
    }

    // Модельні години поточної дати зберігають окреме походження кожного показника.
    private TodayModelPoint[] TodayModels(ForecastGrid grid, TimeZoneInfo zone, IEnumerable<ProviderResult> usable)
    {
        var providers = usable
            .Where(r => r.Provider is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi)
            .OrderBy(r => r.Provider)
            .ToArray();
        // Модельні точки поточної місцевої дати агрегуються окремо від майбутнього прогнозу.
        var rows = providers
            .SelectMany(r =>
                r.Forecast!.Points.Where(p => !r.Forecast.DuplicateTimes.Contains(p.ValidAtUtc))
                    .Select(p => (r.Provider, Point: p))
            )
            .Where(x =>
                x.Point.ValidAtUtc.Offset == TimeSpan.Zero
                && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x.Point.ValidAtUtc, zone).DateTime)
                    == grid.LocalStartDate
            )
            .GroupBy(x => x.Point.ValidAtUtc)
            .OrderBy(g => g.Key);
        var output = new List<TodayModelPoint>();
        foreach (var row in rows.Take(64))
        {
            var unique = row.GroupBy(x => x.Provider).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
            var consensus = ScalarMetrics.ToDictionary(
                m => m,
                m =>
                    CalculateMetric(
                        m,
                        unique.Select(x => new MetricInput(
                            x.Provider,
                            Scalar(x.Point, m),
                            x.Point.Quality.GetValueOrDefault(m, MetricQuality.Missing)
                        ))
                    )
            );
            if (consensus[WeatherMetric.Temperature].Value is not { } temperature)
                continue;
            var metrics = consensus.ToDictionary(
                x => x.Key,
                x => new ModelMetric(
                    x.Value.Value,
                    x.Value.Value is not null ? MetricQuality.Available
                        : x.Value.Incompatible ? MetricQuality.Incompatible
                        : MetricQuality.Missing
                )
                {
                    Contributions = x.Value.Contributions,
                }
            );
            var condition = voting.Vote(
                unique.Select(x => new ConditionInput(
                    x.Provider,
                    x.Point.Condition,
                    x.Point.Quality.GetValueOrDefault(WeatherMetric.Condition, MetricQuality.Missing),
                    consensus[WeatherMetric.Temperature].Contributions.Single(c => c.Provider == x.Provider).Value,
                    x.Point.IsDay,
                    x.Point.Quality.GetValueOrDefault(WeatherMetric.IsDay, MetricQuality.Missing)
                )),
                temperature
            );
            var probability = unique
                .Where(x => x.Point.Precipitation?.Provider == x.Provider)
                .OrderBy(x => x.Provider)
                .Select(x => x.Point.Precipitation)
                .FirstOrDefault(p =>
                    p is not null
                    && p.Provider is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi
                    && p.CoversForecastHour(p.Provider == WeatherProviderId.OpenMeteo ? row.Key.AddHours(-1) : row.Key)
                );
            var sources = metrics
                .Values.SelectMany(m => m.SourceIds)
                .Concat(condition.SourceIds)
                .Concat(probability is null ? [] : new[] { probability.Provider })
                .Distinct()
                .Order()
                .ToArray();
            output.Add(
                new(
                    row.Key,
                    TimeZoneInfo.ConvertTime(row.Key, zone),
                    sources.Length == 1 ? sources[0] : null,
                    temperature,
                    metrics[WeatherMetric.FeelsLike].Value,
                    condition.Value,
                    condition.IsDay,
                    metrics,
                    probability
                )
                {
                    ConditionProvenance = condition,
                }
            );
        }

        return output.ToArray();
    }

    // Астрономічні події вибираються за місцевою датою й повнотою, без усереднення часу.
    private static SolarDay[] SolarDays(ForecastGrid grid, LocationRef location, IEnumerable<ProviderResult> usable) =>
        usable
            .Where(r => r.Provider is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi)
            .SelectMany(r =>
                r.Forecast!.SolarDays.Where(s =>
                    s.Provider == r.Provider
                    && s.Coordinates == location.Location.Coordinates
                    && s.TimeZoneId == grid.Zone.Id
                    && s.LocalDate >= grid.LocalStartDate
                    && s.LocalDate < grid.LocalStartDate.AddDays(5)
                    && s.IsValid()
                )
            )
            .GroupBy(s => (s.Provider, s.LocalDate))
            .Where(g => g.Count() == 1)
            .Select(g => g.Single())
            .GroupBy(s => s.LocalDate)
            .OrderBy(g => g.Key)
            .Select(g =>
                g.OrderByDescending(s => (s.SunriseAtUtc.HasValue ? 1 : 0) + (s.SunsetAtUtc.HasValue ? 1 : 0))
                    .ThenBy(s => s.Provider)
                    .First()
            )
            .ToArray();

    private static string Unit(WeatherMetric metric) =>
        metric switch
        {
            WeatherMetric.Temperature or WeatherMetric.FeelsLike => "C",
            WeatherMetric.WindSpeed => "m/s",
            WeatherMetric.Humidity or WeatherMetric.CloudCover => "%",
            WeatherMetric.SeaLevelPressure => "hPa",
            _ => "m",
        };

    private static double MeanPair(double a, double b)
    {
        // Обчислення середнього центральної пари враховує можливе переповнення суми.
        var sum = a + b;

        return double.IsFinite(sum) ? sum / 2 : a / 2 + b / 2;
    }

    // Єдиний доступ до числових полів використовується в агрегації та перевірці кешу.
    public static double? Scalar(NormalizedForecastPoint p, WeatherMetric metric) =>
        metric switch
        {
            WeatherMetric.Temperature => p.TemperatureC,
            WeatherMetric.FeelsLike => p.FeelsLikeC,
            WeatherMetric.WindSpeed => p.WindSpeedMs,
            WeatherMetric.Humidity => p.HumidityPct,
            WeatherMetric.CloudCover => p.CloudCoverPct,
            WeatherMetric.SeaLevelPressure => p.SeaLevelPressureHpa,
            WeatherMetric.Visibility => p.VisibilityM,
            _ => null,
        };
}
