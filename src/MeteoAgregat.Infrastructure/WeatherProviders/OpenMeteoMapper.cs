using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// JSON Open-Meteo перетворюється на погодинні точки, періоди опадів і астрономію.
public sealed class OpenMeteoMapper(
    WeatherNormalizer normalizer,
    TimeProvider clock,
    IOptions<WeatherHttpOptions> options
)
{
    public ProviderResult Map(byte[] body, WeatherRequest request, ForecastSourceMetadata source)
    {
        var dto = JsonSerializer.Deserialize<OpenMeteoPayload>(body, WeatherJson.Options)
            ?? throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        var map = new ForecastMapping(
            WeatherProviderId.OpenMeteo,
            WeatherCapabilities.OpenMeteo,
            request,
            normalizer,
            clock.GetUtcNow(),
            options.Value.MaxPoints
        );
        var grid = map.Grid(dto.Latitude, dto.Longitude);
        var times = dto.Hourly.Get("time");
        var rows = map.Rows(times).ToArray();
        // Погодинні масиви показників зіставляються за індексом часової мітки.
        for (var i = 0; i < rows.Length; i++)
        {
            var at = map.Timestamp(rows[i]);
            if (at is null || map.Contains(at.Value))
                continue;
            var point = map.Point(at.Value);
            void Scalar(string field, WeatherMetric metric) =>
                point.Scalar(metric, dto.Hourly.Get(field).At(i), dto.HourlyUnits.Get(field).Text());
            Scalar("temperature_2m", WeatherMetric.Temperature);
            Scalar("apparent_temperature", WeatherMetric.FeelsLike);
            Scalar("wind_speed_10m", WeatherMetric.WindSpeed);
            Scalar("relative_humidity_2m", WeatherMetric.Humidity);
            Scalar("cloud_cover", WeatherMetric.CloudCover);
            Scalar("pressure_msl", WeatherMetric.SeaLevelPressure);
            Scalar("visibility", WeatherMetric.Visibility);
            point.Condition(dto.Hourly.Get("weather_code").At(i), WeatherConditionMapper.FromWmo);
            point.Day(dto.Hourly.Get("is_day").At(i));
            // Імовірність опадів Open-Meteo стосується години, що завершується цією міткою.
            point.Precipitation(
                WeatherProviderId.OpenMeteo,
                PrecipitationEvent.AnyPrecipitation,
                dto.Hourly.Get("precipitation_probability").At(i),
                at.Value.AddHours(-1),
                at.Value,
                validUnit: dto.HourlyUnits.Get("precipitation_probability").Text() == "%"
            );
            map.Add(point);
        }

        var result = map.Finish(grid, ForecastMapping.IanaZone(dto.Timezone), source);
        return result.Forecast is { } forecast
            ? result with
            {
                Forecast = forecast with
                {
                    SolarDays = SolarMapping.OpenMeteo(dto, request.Coordinates)
                },
            }
            : result;
    }
}
