using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Forecasting;

// Ключ прогнозу пов’язує ідентичність місця з алгоритмом і конфігурацією джерел.
public sealed class ForecastCacheKeyFactory(
    IOptions<ForecastCacheOptions> options,
    IOptions<OpenMeteoOptions> meteo,
    IOptions<OpenWeatherOptions> weather,
    IOptions<MetNorwayOptions> met,
    IOptions<WeatherApiOptions> api,
    IOptions<WeatherNormalizationOptions> normalization
)
{
    // Версія конфігурації враховує доступність джерел без включення самих секретів.
    public string ProviderVersion =>
        Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{options.Value.ProviderConfigRevision}|om-v1:{meteo.Value.Enabled}|ow-v1:{weather.Value.Enabled}:{!string.IsNullOrWhiteSpace(weather.Value.ApiKey)}|met-v2:{met.Value.Enabled}:{met.Value.HasValidIdentification()}|wa-v1:{api.Value.Enabled}:{!string.IsNullOrWhiteSpace(api.Value.ApiKey)}:{api.Value.ForecastDays}|{System.Text.Json.JsonSerializer.Serialize(normalization.Value)}"
                    )
                )
            )
        )[..32];

    public ForecastCacheKey Create(
        Coordinates coordinates,
        string? zone,
        DateTimeOffset now,
        string algorithm = ForecastPacket.AlgorithmVersion
    )
    {
        // Ключ кешу розрізняє координати, часову зону, місцеву дату й версію алгоритму.
        var canonical = IanaTimeZone.Validate(zone);
        DateOnly? day = canonical is null
            ? null
            : DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(canonical)).DateTime
            );
        var version = ProviderVersion;
        var value = string.Create(
            CultureInfo.InvariantCulture,
            $"forecast-v1|{coordinates.Key}|{canonical ?? "provisional"}|{day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "unknown"}|5d|3h|{algorithm}|{version}"
        );
        if (value.Length > 400)
            throw new ArgumentException("Cache key too long.");
        return new(value, coordinates, canonical, day, algorithm, version);
    }
}
