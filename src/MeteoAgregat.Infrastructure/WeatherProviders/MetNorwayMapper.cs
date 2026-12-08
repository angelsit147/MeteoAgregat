using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// MET-дані відокремлюють миттєві показники від категорій погоди за часовими періодами.
public sealed class MetNorwayMapper(
    WeatherNormalizer normalizer,
    TimeProvider clock,
    IOptions<WeatherHttpOptions> options
)
{
    public ProviderResult Map(byte[] body, WeatherRequest request, ForecastSourceMetadata source)
    {
        var dto = JsonSerializer.Deserialize<MetNorwayPayload>(body, WeatherJson.Options)
            ?? throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        if (dto.Type.Text() != "Feature" || dto.Geometry.Get("type").Text() != "Point")
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        var map = new ForecastMapping(
            WeatherProviderId.MetNorway,
            WeatherCapabilities.MetNorway,
            request,
            normalizer,
            clock.GetUtcNow(),
            options.Value.MaxPoints
        );
        var coordinates = dto.Geometry.Get("coordinates");
        var grid = map.Grid(coordinates.At(1), coordinates.At(0));
        var meta = dto.Properties.Get("meta");
        DateTimeOffset? issued = null;
        if (
            ForecastMapping.TryIso(meta.Get("updated_at").Text(), out var timestamp)
            && timestamp <= clock.GetUtcNow().AddMinutes(5)
        )
            issued = timestamp.ToUniversalTime();
        else
            map.Warn("missing_issued_at");
        var units = meta.Get("units");
        foreach (var row in map.Rows(dto.Properties.Get("timeseries")))
        {
            var at = map.Timestamp(row.Get("time"));
            if (at is null || map.Contains(at.Value))
                continue;
            var data = row.Get("data");
            var instant = data.Get("instant").Get("details");
            var point = map.Point(at.Value);
            void Scalar(string field, WeatherMetric metric) =>
                point.Scalar(metric, instant.Get(field), units.Get(field).Text());
            Scalar("air_temperature", WeatherMetric.Temperature);
            Scalar("apparent_air_temperature", WeatherMetric.FeelsLike);
            Scalar("wind_speed", WeatherMetric.WindSpeed);
            Scalar("relative_humidity", WeatherMetric.Humidity);
            Scalar("cloud_area_fraction", WeatherMetric.CloudCover);
            Scalar("air_pressure_at_sea_level", WeatherMetric.SeaLevelPressure);
            map.Add(point);
            if (data.ValueKind != JsonValueKind.Object)
                continue;
            // Періодні категорії MET зберігаються окремо від миттєвих показників.
            foreach (var period in data.EnumerateObject())
            {
                if (
                    !period.Name.StartsWith("next_", StringComparison.Ordinal)
                    || !period.Name.EndsWith("_hours", StringComparison.Ordinal)
                )
                    continue;
                if (period.Name.Length <= 11)
                {
                    map.Warn("invalid_period");
                    continue;
                }

                var middle = period.Name.AsSpan(5, period.Name.Length - 11);
                if (
                    !int.TryParse(middle, NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
                    || hours is < 1 or > 24
                )
                {
                    map.Warn("invalid_period");
                    continue;
                }

                var raw = period.Value.Get("summary").Get("symbol_code");
                var (condition, day, safeCode) = WeatherConditionMapper.FromMetNorway(raw.Text());
                var quality =
                    raw.IsMissing() ? MetricQuality.Missing
                    : condition == WeatherCondition.Unknown ? MetricQuality.Invalid
                    : MetricQuality.Available;
                map.AddPeriod(
                    new(at.Value, at.Value.AddHours(hours), raw.IsMissing() ? null : condition, day, safeCode, quality)
                );
            }
        }

        return map.Finish(grid, null, source with
        {
            ProviderIssuedAtUtc = issued
        });
    }
}
