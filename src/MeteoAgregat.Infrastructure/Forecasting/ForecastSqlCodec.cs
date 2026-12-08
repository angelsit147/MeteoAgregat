using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Persistence.Entities;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Кодування SQL-пакета узгоджує табличні показники з повними JSON-метаданими.
public static class ForecastSqlCodec
{
    private const string Schema = "forecast-sql-v1";
    private static readonly JsonSerializerOptions Json = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            MaxDepth = 32,
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new MetricSetConverter());
        options.Converters.Add(new CoordinatesConverter());
        return options;
    }

    private sealed record CoordinateFields(decimal Latitude, decimal Longitude);

    private sealed class CoordinatesConverter : JsonConverter<Coordinates>
    {
        public override Coordinates Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var fields = JsonSerializer.Deserialize<CoordinateFields>(ref reader, options) ?? throw new JsonException();
            try
            {
                return new(fields.Latitude, fields.Longitude);
            }
            catch (LocationException)
            {
                throw new JsonException("Invalid coordinates.");
            }
        }

        public override void Write(Utf8JsonWriter writer, Coordinates value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new CoordinateFields(value.Latitude, value.Longitude), options);
    }

    private sealed class MetricSetConverter : JsonConverter<IReadOnlySet<WeatherMetric>>
    {
        public override IReadOnlySet<WeatherMetric> Read(
            ref Utf8JsonReader reader,
            Type type,
            JsonSerializerOptions options
        ) => JsonSerializer.Deserialize<HashSet<WeatherMetric>>(ref reader, options) ?? throw new JsonException();

        public override void Write(
            Utf8JsonWriter writer,
            IReadOnlySet<WeatherMetric> value,
            JsonSerializerOptions options
        ) => JsonSerializer.Serialize(writer, value.Order().ToArray(), options);
    }

    private sealed record Coverage(
        string Version,
        ForecastGrid Range,
        bool ReducedSources,
        IReadOnlyList<string> Warnings,
        IReadOnlyList<ForecastDay> Days,
        int PointCount,
        string Digest,
        IReadOnlyList<TodayModelPoint> TodayModel,
        IReadOnlyList<SolarDay> SolarDays
    );

    private sealed record Providers(string Version, IReadOnlyList<ForecastProviderSummary> Results);

    private sealed record PointMetadata(string Version, ConsensusPoint Point);

    // Пакет розкладається на знімок і точки зі збереженням походження та контрольної суми.
    public static void Write(ForecastSnapshot row, ForecastCacheKey key, StoredForecast stored)
    {
        var p = stored.Packet;
        row.CacheKey = key.Value;
        row.Latitude = key.Coordinates.Latitude;
        row.Longitude = key.Coordinates.Longitude;
        row.TimeZoneId = p.Range.Zone.Id;
        row.LocalStartDate = p.Range.LocalStartDate;
        row.AlgorithmVersion = key.AlgorithmVersion;
        row.ProviderConfigVersion = key.ProviderConfigVersion;
        row.CollectionStartedAtUtc = p.CollectionStartedAtUtc;
        row.AggregatedAtUtc = p.AggregatedAtUtc;
        row.ExpiresAtUtc = stored.ExpiresAtUtc;
        row.Status = p.Status;
        row.Points = p
            .Points.Select(x => new ForecastPoint
            {
                SnapshotId = row.Id,
                ValidAtUtc = x.ValidAtUtc,
                TemperatureC = x.Metrics[WeatherMetric.Temperature].Value,
                FeelsLikeC = x.Metrics[WeatherMetric.FeelsLike].Value,
                WindSpeedMs = x.Metrics[WeatherMetric.WindSpeed].Value,
                HumidityPct = x.Metrics[WeatherMetric.Humidity].Value,
                CloudCoverPct = x.Metrics[WeatherMetric.CloudCover].Value,
                SeaLevelPressureHpa = x.Metrics[WeatherMetric.SeaLevelPressure].Value,
                VisibilityM = x.Metrics[WeatherMetric.Visibility].Value,
                Condition = x.Condition.Value,
                IsDay = x.Condition.IsDay,
                ProvenanceJson = JsonSerializer.Serialize(new PointMetadata(Schema, x), Json),
                QualityFlagsJson = "[\"forecast-sql-v1\"]",
            })
            .ToArray();
        row.ProvenanceJson = JsonSerializer.Serialize(new Providers(Schema, p.ProviderResults), Json);
        row.CoverageJson = JsonSerializer.Serialize(
            new Coverage(
                Schema,
                p.Range,
                p.ReducedSources,
                p.Warnings,
                p.Days,
                p.Points.Count,
                Digest(row.Points, row.ProvenanceJson, p.TodayModel, p.SolarDays),
                p.TodayModel,
                p.SolarDays
            ),
            Json
        );
        if (
            row.CoverageJson.Length + row.ProvenanceJson.Length > 524288
            || row.Points.Sum(x => x.ProvenanceJson.Length) > 2097152
        )
            throw new JsonException("Forecast metadata exceeds bounded capacity.");
    }

    // Несумісний або пошкоджений SQL-знімок відхиляється замість часткового відновлення.
    public static StoredForecast? Read(ForecastSnapshot row)
    {
        try
        {
            if (
                row.AlgorithmVersion != ForecastPacket.AlgorithmVersion
                || row.CoverageJson.Length + row.ProvenanceJson.Length > 524288
                || row.Points.Count is < 1 or > 64
                || row.Points.Sum(x => x.ProvenanceJson.Length) > 2097152
            )
                return null;
            // Пакет відновлюється лише за узгоджених версій, метаданих і контрольного дайджесту.
            var coverage = JsonSerializer.Deserialize<Coverage>(row.CoverageJson, Json)!;
            var providers = JsonSerializer.Deserialize<Providers>(row.ProvenanceJson, Json)!;
            if (coverage.SolarDays.Any(s => s is null) || coverage.TodayModel.Any(m => m is null))
                return null;
            if (
                providers.Results.Any(x => x is null || x.Periods.Any(t => t is null))
                || coverage.Days.Any(x => x is null)
            )
                return null;
            if (
                coverage.Version != Schema
                || providers.Version != Schema
                || coverage.PointCount != row.Points.Count
                || coverage.Digest != Digest(row.Points, row.ProvenanceJson, coverage.TodayModel, coverage.SolarDays)
                || coverage.Range.Zone.Id != row.TimeZoneId
                || coverage.Range.LocalStartDate != row.LocalStartDate
            )
                return null;
            var points = new List<ConsensusPoint>();
            foreach (var r in row.Points.OrderBy(x => x.ValidAtUtc))
            {
                // Дубльовані значення SQL-полів звіряються з повними метаданими відповідної точки.
                var meta = JsonSerializer.Deserialize<PointMetadata>(r.ProvenanceJson, Json)!;
                if (meta.Point.Metrics.Values.Any(x => x is null || x.Contributions.Any(c => c is null)))
                    return null;
                if (
                    meta.Version != Schema
                    || r.QualityFlagsJson != "[\"forecast-sql-v1\"]"
                    || meta.Point.ValidAtUtc != r.ValidAtUtc
                    || !Columns(r)
                        .SequenceEqual(ConsensusCalculator.ScalarMetrics.Select(m => meta.Point.Metrics[m].Value))
                    || r.Condition != meta.Point.Condition.Value
                    || r.IsDay != meta.Point.Condition.IsDay
                )
                    return null;
                points.Add(meta.Point);
            }

            var location = new LocationRef(
                Guid.Empty,
                new(null, null, null, null, null, null, new(row.Latitude, row.Longitude), row.TimeZoneId)
            );
            return new(
                new(
                    location,
                    coverage.Range,
                    row.CollectionStartedAtUtc,
                    row.AggregatedAtUtc,
                    row.Status,
                    coverage.ReducedSources,
                    coverage.Warnings,
                    providers.Results,
                    points,
                    coverage.Days
                )
                {
                    TodayModel = coverage.TodayModel,
                    SolarDays = coverage.SolarDays,
                },
                row.ExpiresAtUtc
            );
        }
        catch (Exception e)
            when (e
                    is JsonException
                        or NotSupportedException
                        or ArgumentException
                        or KeyNotFoundException
                        or NullReferenceException
            )
        {
            return null;
        }
    }

    private static double?[] Columns(ForecastPoint r) =>
        [
            r.TemperatureC,
            r.FeelsLikeC,
            r.WindSpeedMs,
            r.HumidityPct,
            r.CloudCoverPct,
            r.SeaLevelPressureHpa,
            r.VisibilityM,
        ];

    private static string Digest(
        IEnumerable<ForecastPoint> rows,
        string providers,
        IReadOnlyList<TodayModelPoint> today,
        IReadOnlyList<SolarDay> solar
    ) =>
        Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    providers
                        + "\n"
                        + JsonSerializer.Serialize(today, Json)
                        + "\n"
                        + JsonSerializer.Serialize(solar, Json)
                        + "\n"
                        + JsonSerializer.Serialize(
                            rows.OrderBy(x => x.ValidAtUtc)
                                .Select(x => new
                                {
                                    x.ValidAtUtc,
                                    Values = Columns(x),
                                    x.Condition,
                                    x.IsDay,
                                    x.ProvenanceJson,
                                    x.QualityFlagsJson,
                                }),
                            Json
                        )
                )
            )
        );
}
