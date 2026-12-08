using System.Globalization;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Адаптер WeatherAPI отримує прогноз на налаштовану кількість календарних дат.
public sealed class WeatherApiProvider(
    HttpClient client,
    WeatherHttp http,
    WeatherProviderRunner runner,
    WeatherApiMapper mapper,
    IOptions<WeatherApiOptions> options
) : IWeatherProvider
{
    public WeatherProviderId Id => WeatherProviderId.WeatherApi;

    public ProviderCapabilities Capabilities => WeatherCapabilities.ForWeatherApi(options.Value.ForecastDays);

    // Відповідь проходить класифікацію помилок WeatherAPI та нормалізацію показників.
    public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken) =>
        runner.RunAsync(
            Id,
            request,
            async ct =>
            {
                var settings = options.Value;
                if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.ApiKey))
                    return new(Id, ProviderStatus.NotConfigured, ProviderFailure.NotConfigured);
                var coordinates = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{request.Coordinates.Latitude:F4},{request.Coordinates.Longitude:F4}"
                );
                using var message = new HttpRequestMessage(
                    HttpMethod.Get,
                    "https://api.weatherapi.com/v1/forecast.json?q="
                        + Uri.EscapeDataString(coordinates)
                        + "&days="
                        + settings.ForecastDays.ToString(CultureInfo.InvariantCulture)
                        + "&aqi=no&alerts=no&lang=uk&key="
                        + Uri.EscapeDataString(settings.ApiKey)
                );
                message.Headers.Accept.ParseAdd("application/json");
                var response = await http.FetchAsync(client, Id, message, ct, classifyError: WeatherApiErrors.Classify);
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
