using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Політика кешу перевіряє строк, структуру та узгодженість прогнозу перед використанням.
public sealed class ForecastCachePolicy(
    IOptions<ForecastCacheOptions> options,
    WeatherNormalizer? normalizer = null
)
{
    public DateTimeOffset? Expiry(ForecastPacket packet)
    {
        // Строк кешу відраховується від початку збору, а не від останнього читання.
        var expires = packet.CollectionStartedAtUtc.AddMinutes(Math.Min(options.Value.TtlMinutes, 60));
        var usedMet = packet.Points.Any(p =>
            p.Metrics.Values.Any(m => m.Contributions.Any(c => c.Provider == WeatherProviderId.MetNorway && c.Accepted))
            || p.Condition.SourceIds.Contains(WeatherProviderId.MetNorway)
        );
        // Строк MET обмежує пакет лише за фактичного внеску цього джерела.
        if (usedMet)
        {
            var met = packet.ProviderResults.SingleOrDefault(p => p.Provider == WeatherProviderId.MetNorway);
            if (met is not { ForecastAvailable: true, Source.HttpExpiresAtUtc: { } fresh })
                return null;
            if (fresh < expires)
                expires = fresh;
        }

        return expires > packet.AggregatedAtUtc ? expires : null;
    }

    public bool IsValid(StoredForecast stored, ForecastCacheKey key, DateTimeOffset now)
    {
        var p = stored.Packet;
        if (
            key.AlgorithmVersion != ForecastPacket.AlgorithmVersion
            || p.CollectionStartedAtUtc.Offset != TimeSpan.Zero
            || p.AggregatedAtUtc.Offset != TimeSpan.Zero
            || stored.ExpiresAtUtc.Offset != TimeSpan.Zero
            || p.CollectionStartedAtUtc > p.AggregatedAtUtc
            || p.AggregatedAtUtc > now
            || stored.ExpiresAtUtc <= now
            || stored.ExpiresAtUtc <= p.AggregatedAtUtc
            || Expiry(p) is not { } cap
            || stored.ExpiresAtUtc > cap
            || p.Location.Location.Coordinates != key.Coordinates
            || IanaTimeZone.Validate(p.Range.Zone.Id) is null
            || key.TimeZoneId is not null && key.TimeZoneId != p.Range.Zone.Id
            || key.LocalStartDate is not null && key.LocalStartDate != p.Range.LocalStartDate
            || p.Range.ReferenceAtUtc.Offset != TimeSpan.Zero
            || p.Range.EndExclusiveUtc.Offset != TimeSpan.Zero
            || p.Range.Slots.Any(x => x.Offset != TimeSpan.Zero)
            || p.Range.ReferenceAtUtc != p.AggregatedAtUtc
            || p.Range.ReferenceAtUtc > now
            || !Enum.IsDefined(p.Status)
            || p.Points.Count is < 1 or > 64
            || p.ProviderResults.Count != 4
            || p.ProviderResults.Select(r => r.Provider).Distinct().Count() != 4
            || p.ProviderResults.Any(r =>
                !Enum.IsDefined(r.Provider)
                || !Enum.IsDefined(r.Status)
                || !Enum.IsDefined(r.Failure)
                || r.ForecastAvailable && r.Source is null
                || r.Source is { } s && (s.DownloadedAtUtc > s.ValidatedAtUtc || s.ValidatedAtUtc > p.AggregatedAtUtc)
            )
        )
            return false;
        // Часові межі, склад показників і походження даних перевіряються як інваріанти пакета.
        var expected = Grid(p, p.Location, p.Range.ReferenceAtUtc);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(p.Range.Zone.Id);
        if (
            p.SolarDays.Count > 5
            || p.SolarDays.Any(s => s is null)
            || p.SolarDays.Select(s => s.LocalDate).Distinct().Count() != p.SolarDays.Count
            || p.SolarDays.Any(s =>
                s is null
                || !s.IsValid()
                || s.Coordinates != p.Location.Location.Coordinates
                || s.TimeZoneId != p.Range.Zone.Id
                || s.LocalDate < p.Range.LocalStartDate
                || s.LocalDate >= p.Range.LocalStartDate.AddDays(5)
                || !p.ProviderResults.Any(r => r.Provider == s.Provider && r.ForecastAvailable)
            )
        )
            return false;
        if (
            p.TodayModel.Count > 64
            || p.TodayModel.Any(x => x is null)
            || !p
                .TodayModel.Select(x => x.ValidAtUtc)
                .SequenceEqual(p.TodayModel.Select(x => x.ValidAtUtc).Distinct().Order())
            || p.TodayModel.Any(x =>
                x.ValidAtUtc.Offset != TimeSpan.Zero
                || !double.IsFinite(x.TemperatureC)
                || x.FeelsLikeC is { } feelsLike && !double.IsFinite(feelsLike)
                || x.Condition is { } condition && !Enum.IsDefined(condition)
                || x.Metrics is null
                || x.Metrics.Count != ConsensusCalculator.ScalarMetrics.Count
                || !ConsensusCalculator.ScalarMetrics.All(x.Metrics.ContainsKey)
                || x.Metrics.Values.Any(m =>
                    m is null
                    || !Enum.IsDefined(m.Quality)
                    || (m.Value is not null) != (m.Quality == MetricQuality.Available)
                    || m.Value is { } number && !double.IsFinite(number)
                )
                || x.Metrics[WeatherMetric.Temperature].Value != x.TemperatureC
                || x.Metrics[WeatherMetric.FeelsLike].Value != x.FeelsLikeC
                || !x.HasMatchingPrecipitationPeriod()
                || !ValidModel(x, p)
                || DateOnly.FromDateTime(x.LocalTimeWithOffset.DateTime) != p.Range.LocalStartDate
                || !x.LocalTimeWithOffset.EqualsExact(TimeZoneInfo.ConvertTime(x.ValidAtUtc, zone))
            )
        )
            return false;
        if (
            expected.LocalStartDate != p.Range.LocalStartDate
            || expected.EndExclusiveUtc != p.Range.EndExclusiveUtc
            || !expected.Slots.SequenceEqual(p.Range.Slots)
            || !p.Points.Select(x => x.ValidAtUtc).SequenceEqual(expected.Slots)
            || !p.Points.Any(x => x.Metrics.GetValueOrDefault(WeatherMetric.Temperature)?.Value is not null)
        )
            return false;
        foreach (var point in p.Points)
        {
            var local = TimeZoneInfo.ConvertTime(point.ValidAtUtc, zone);
            if (
                point.Precipitation is { } chance
                && (
                    !chance.CoversForecastHour(point.ValidAtUtc)
                    || !p.ProviderResults.Any(r => r.Provider == chance.Provider && r.ForecastAvailable)
                )
            )
                return false;
            if (
                point.ValidAtUtc.Offset != TimeSpan.Zero
                || point.LocalDate != DateOnly.FromDateTime(local.DateTime)
                || point.LocalTimeWithOffset != local
                || point.LocalTimeWithOffset.Offset != local.Offset
                || point.Metrics.Count != 7
                || !ConsensusCalculator.ScalarMetrics.All(point.Metrics.ContainsKey)
            )
                return false;
            foreach (var m in point.Metrics.Values)
            {
                if (
                    m is null
                    || m.SourceIds.Count != m.SourceIds.Distinct().Count()
                    || m.Contributions.Select(c => c.Provider).Distinct().Count() != m.Contributions.Count
                    || m.Contributions.Any(c =>
                        !Enum.IsDefined(c.Provider)
                        || !Enum.IsDefined(c.Quality)
                        || c.Value.HasValue && !double.IsFinite(c.Value.Value)
                        || c.Accepted && (c.Value is null || c.Quality != MetricQuality.Available)
                    )
                    || !m.SourceIds.SequenceEqual(m.Contributions.Where(c => c.Accepted).Select(c => c.Provider))
                    || m.Value.HasValue != (m.SourceCount > 0)
                    || m.Value is { } v && !double.IsFinite(v)
                )
                    return false;
            }
        }

        var original = Project(stored, p.Location, p.AggregatedAtUtc, rebindLocationZone: false);
        if (
            original is null
            || p.Days.Count != 5
            || original.Status != p.Status
            || original.ReducedSources != p.ReducedSources
        )
            return false;
        for (var i = 0; i < 5; i++)
        {
            var a = p.Days[i];
            var b = original.Days[i];
            if (
                a is null
                || a.LocalDate != b.LocalDate
                || a.ExpectedPointCount != b.ExpectedPointCount
                || a.AvailableTemperatureCount != b.AvailableTemperatureCount
                || a.FirstAvailableAtUtc != b.FirstAvailableAtUtc
                || a.MinTemperatureC != b.MinTemperatureC
                || a.MaxTemperatureC != b.MaxTemperatureC
                || a.PartialCoverage != b.PartialCoverage
                || !a.PointTimesUtc.SequenceEqual(b.PointTimesUtc)
            )
                return false;
        }

        return Project(stored, p.Location, now, rebindLocationZone: false) is not null;
    }

    private bool ValidModel(TodayModelPoint point, ForecastPacket packet)
    {
        bool Source(WeatherProviderId id) =>
            id is WeatherProviderId.OpenMeteo or WeatherProviderId.WeatherApi
            && packet.ProviderResults.Any(r => r.Provider == id && r.ForecastAvailable);
        var norm = normalizer ?? new WeatherNormalizer(new());
        var math = new ConsensusCalculator(norm, new(norm));
        foreach (var pair in point.Metrics)
        {
            var metric = pair.Value;
            if (
                metric.Contributions.Count > 2
                || metric.Contributions.Any(c =>
                    c is null
                    || !Source(c.Provider)
                    || !Enum.IsDefined(c.Quality)
                    || c.Value is { } v && !double.IsFinite(v)
                )
                || metric.Contributions.Select(c => c.Provider).Distinct().Count() != metric.Contributions.Count
            )
                return false;
            // Збережені модельні значення звіряються з повторним обчисленням за внесками джерел.
            var canonical = math.CalculateMetric(
                pair.Key,
                metric.Contributions.Select(c => new MetricInput(c.Provider, c.Value, c.Quality))
            );
            if (
                canonical.Value != metric.Value
                || !canonical.SourceIds.SequenceEqual(metric.SourceIds)
                || !canonical
                    .Contributions.Select(c => c.Accepted)
                    .SequenceEqual(metric.Contributions.Select(c => c.Accepted))
            )
                return false;
        }

        var condition = point.ConditionProvenance;
        if (
            condition is null
            || condition.Value != point.Condition
            || condition.IsDay != point.IsDay
            || condition.SourceIds.Distinct().Count() != condition.SourceIds.Count
            || condition.SourceIds.Any(s => !Source(s))
            || condition.MissingSourceIds.Distinct().Count() != condition.MissingSourceIds.Count
            || condition.MissingSourceIds.Any(s => !Source(s) || condition.SourceIds.Contains(s))
            || condition.SelectedProvider is { } selected && !condition.SourceIds.Contains(selected)
            || condition.Value is not null && condition.SelectedProvider is null
        )
            return false;
        var sources = point
            .Metrics.Values.SelectMany(m => m.SourceIds)
            .Concat(condition.SourceIds)
            .Concat(point.Precipitation is null ? [] : new[] { point.Precipitation.Provider })
            .Distinct()
            .ToArray();
        if (point.Provider != (sources.Length == 1 ? sources[0] : (WeatherProviderId?)null))
            return false;
        return point.Precipitation is null || Source(point.Precipitation.Provider);
    }

    private static ForecastGrid Grid(ForecastPacket packet, LocationRef location, DateTimeOffset now) =>
        TimeAligner.CreateGrid(
            location with
            {
                Location = location.Location with
                {
                    TimeZoneId = packet.Range.Zone.Id
                },
            },
            [],
            now
        ) with
        {
            Zone = packet.Range.Zone,
        };

    public static ForecastPacket? Project(
        StoredForecast stored,
        LocationRef location,
        DateTimeOffset now,
        bool rebindLocationZone = true
    )
    {
        var p = stored.Packet;
        if (now < p.AggregatedAtUtc || now >= stored.ExpiresAtUtc)
            return null;
        var grid = Grid(p, location, now);
        var callerZone = IanaTimeZone.Validate(location.Location.TimeZoneId);
        if (rebindLocationZone)
        {
            if (callerZone is not null && callerZone != grid.Zone.Id)
                return null;
            if (callerZone is not null)
                grid = grid with
                {
                    Zone = grid.Zone with
                    {
                        Source = "location",
                        IsFallback = false
                    }
                };
            else if (grid.Zone.Source == "location")
                grid = grid with
                {
                    Zone = grid.Zone with
                    {
                        Source = "cache"
                    }
                };
        }

        if (grid.LocalStartDate != p.Range.LocalStartDate || grid.EndExclusiveUtc != p.Range.EndExclusiveUtc)
            return null;
        // Проєкція відкидає минулі точки без зміни медіан і строку актуальності пакета.
        var points = p.Points.Where(x => x.ValidAtUtc >= now).ToArray();
        if (
            !points.Select(x => x.ValidAtUtc).SequenceEqual(grid.Slots)
            || !points.Any(x => x.Metrics[WeatherMetric.Temperature].Value.HasValue)
        )
            return null;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(grid.Zone.Id);
        var days = Enumerable
            .Range(0, 5)
            .Select(d =>
            {
                var date = grid.LocalStartDate.AddDays(d);
                var rows = points.Where(x => x.LocalDate == date).ToArray();
                var values = rows.Select(x => x.Metrics[WeatherMetric.Temperature].Value).OfType<double>().ToArray();
                return new ForecastDay(
                    date,
                    rows.Select(x => x.ValidAtUtc).ToArray(),
                    rows.FirstOrDefault(x => !x.MissingTemperature)?.ValidAtUtc,
                    values.Length == 0 ? null : values.Min(),
                    values.Length == 0 ? null : values.Max(),
                    rows.Length,
                    values.Length,
                    date == grid.LocalStartDate && TimeZoneInfo.ConvertTime(now, zone).TimeOfDay > TimeSpan.Zero
                        || rows.Length == 0
                        || rows.Any(x => x.MissingMetrics || x.MissingTemperature)
                );
            })
            .ToArray();
        string[] derived =
        [
            "missing_temperature_slots",
            "reduced_temperature_sources",
            "reduced_metric_sources",
            "missing_metrics",
            "condition_disagreement",
            "condition_tie",
        ];
        // Похідні попередження переобчислюються лише для точок, що залишилися у прогнозі.
        var warnings = p.Warnings.Except(derived).ToList();
        if (rebindLocationZone)
        {
            warnings.Remove("location_timezone_invalid");
            if (location.Location.TimeZoneId is not null && callerZone is null)
                warnings.Add("location_timezone_invalid");
            if (!grid.Zone.IsFallback)
                warnings.Remove("timezone_utc_fallback");
        }

        if (points.Any(x => x.MissingTemperature))
            warnings.Add(derived[0]);
        if (points.Any(x => x.ReducedSources))
            warnings.Add(derived[1]);
        if (points.Any(x => x.Metrics.Values.Any(m => m.ReducedSources)))
            warnings.Add(derived[2]);
        if (points.Any(x => x.MissingMetrics))
            warnings.Add(derived[3]);
        if (points.Any(x => x.Condition.Disagreement))
            warnings.Add(derived[4]);
        if (points.Any(x => x.Condition.Tie))
            warnings.Add(derived[5]);
        var partial =
            grid.Zone.IsFallback || grid.Zone.HasConflict || points.Any(x => x.MissingMetrics || x.MissingTemperature);
        var degraded =
            p.ProviderResults.Any(x => !x.ForecastAvailable)
            || points.Any(x => x.Metrics.Values.Any(m => m.ReducedSources));
        return p with
        {
            Location = location,
            Range = grid,
            Points = points,
            Days = days,
            Warnings = warnings,
            ProviderResults = p
                .ProviderResults.Select(x =>
                    x with
                    {
                        Periods = x
                            .Periods.Where(t => t.EndAtUtc > now && t.StartAtUtc < grid.EndExclusiveUtc)
                            .ToArray(),
                    }
                )
                .ToArray(),
            ReducedSources = points.Any(x => x.ReducedSources),
            Status =
                partial ? ForecastStatus.Partial
                : degraded ? ForecastStatus.Degraded
                : ForecastStatus.Complete,
        };
    }
}
