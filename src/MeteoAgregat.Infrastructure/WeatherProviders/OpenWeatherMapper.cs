using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Тригодинні дані OpenWeather приводяться до спільного формату метеопоказників.
public sealed class OpenWeatherMapper(
    WeatherNormalizer normalizer,
    TimeProvider clock,
    IOptions<WeatherHttpOptions> options
)
{
    public ProviderResult Map(byte[] body, WeatherRequest request, ForecastSourceMetadata source)
    {
        var dto = JsonSerializer.Deserialize<OpenWeatherPayload>(body, WeatherJson.Options)
            ?? throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        if (
            !(
                dto.Cod.Text() == "200"
                || dto.Cod.ValueKind == JsonValueKind.Number && dto.Cod.TryGetInt32(out var code) && code == 200
            )
        )
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        var map = new ForecastMapping(
            WeatherProviderId.OpenWeather,
            WeatherCapabilities.OpenWeather,
            request,
            normalizer,
            clock.GetUtcNow(),
            options.Value.MaxPoints
        );
        var grid = map.Grid(dto.City.Get("coord").Get("lat"), dto.City.Get("coord").Get("lon"));
        foreach (var row in map.Rows(dto.List))
        {
            var at = map.Timestamp(row.Get("dt"));
            if (at is null || map.Contains(at.Value))
                continue;
            var point = map.Point(at.Value);
            var main = row.Get("main");
            point.Scalar(WeatherMetric.Temperature, main.Get("temp"), "celsius");
            point.Scalar(WeatherMetric.FeelsLike, main.Get("feels_like"), "celsius");
            point.Scalar(WeatherMetric.WindSpeed, row.Get("wind").Get("speed"), "m/s");
            point.Scalar(WeatherMetric.Humidity, main.Get("humidity"), "%");
            point.Scalar(WeatherMetric.CloudCover, row.Get("clouds").Get("all"), "%");
            point.Scalar(WeatherMetric.SeaLevelPressure, main.Get("sea_level"), "hPa");
            point.PressureSource = "main.sea_level";
            // Основне поле тиску доповнюється резервним зі збереженням походження значення.
            if (point.Quality(WeatherMetric.SeaLevelPressure) != MetricQuality.Available)
            {
                point.Scalar(WeatherMetric.SeaLevelPressure, main.Get("pressure"), "hPa");
                point.PressureSource = "main.pressure";
            }

            point.Scalar(WeatherMetric.Visibility, row.Get("visibility"), "m");
            // Досягнення межі видимості не означає точного значення для медіанної агрегації.
            point.VisibilityCap(10000);
            point.Condition(row.Get("weather").At(0).Get("id"), WeatherConditionMapper.FromOpenWeather);
            point.Day(row.Get("sys").Get("pod"), pod: true);

            point.Precipitation(
                WeatherProviderId.OpenWeather,
                PrecipitationEvent.AnyPrecipitation,
                row.Get("pop"),
                null,
                null,
                fraction: true
            );
            map.Add(point);
        }

        return map.Finish(grid, null, source);
    }
}
