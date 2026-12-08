using System.Globalization;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Адаптер Open-Meteo отримує погодинні дані й астрономію та передає їх нормалізатору.
public sealed class OpenMeteoProvider(
    HttpClient client,
    WeatherHttp http,
    WeatherProviderRunner runner,
    OpenMeteoMapper mapper,
    IOptions<OpenMeteoOptions> options
) : IWeatherProvider
{
    public WeatherProviderId Id => WeatherProviderId.OpenMeteo;

    public ProviderCapabilities Capabilities => WeatherCapabilities.OpenMeteo;

    // Запит задає одиниці, UTC-мітки й автоматичну часову зону для подальшого узгодження.
    public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken) =>
        runner.RunAsync(
            Id,
            request,
            async ct =>
            {
                if (!options.Value.Enabled)
                    return new(Id, ProviderStatus.NotConfigured, ProviderFailure.NotConfigured);
                var query =
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"https://api.open-meteo.com/v1/forecast?latitude={request.Coordinates.Latitude:F4}&longitude={request.Coordinates.Longitude:F4}"
                    )
                    + "&hourly=temperature_2m,apparent_temperature,wind_speed_10m,relative_humidity_2m,cloud_cover,pressure_msl,visibility,weather_code,is_day,precipitation_probability"
                    + "&daily=sunrise,sunset&temperature_unit=celsius&wind_speed_unit=ms&timeformat=unixtime&timezone=auto&forecast_days=7";
                if (request.AltitudeMeters.HasValue)
                    query += "&elevation=" + request.AltitudeMeters.Value.ToString(CultureInfo.InvariantCulture);
                using var message = new HttpRequestMessage(HttpMethod.Get, query);
                message.Headers.Accept.ParseAdd("application/json");
                var response = await http.FetchAsync(client, Id, message, ct);
                return mapper.Map(
                    response.Body,
                    request,
                    new(
                        response.CompletedAtUtc,
                        response.CompletedAtUtc,
                        null,
                        response.Headers.FreshUntilUtc,
                        response.Headers.LastModified,
                        WeatherTransport.Download,
                        response.Headers.Status,
                        ResponseExpiresAtUtc: response.Headers.ExpiresAtUtc,
                        ResponseDateAtUtc: response.Headers.ResponseDate,
                        ResponseAgeSeconds: response.Headers.AgeSeconds
                    )
                );
            },
            cancellationToken
        );
}
