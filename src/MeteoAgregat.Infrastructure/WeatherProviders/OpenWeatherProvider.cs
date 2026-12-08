using System.Globalization;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Адаптер OpenWeather отримує п’ятиденну серію для перетворення до спільної моделі.
public sealed class OpenWeatherProvider(
    HttpClient client,
    WeatherHttp http,
    WeatherProviderRunner runner,
    OpenWeatherMapper mapper,
    IOptions<OpenWeatherOptions> options
) : IWeatherProvider
{
    public WeatherProviderId Id => WeatherProviderId.OpenWeather;

    public ProviderCapabilities Capabilities => WeatherCapabilities.OpenWeather;

    // Налаштований ключ і координати використовуються через спільний HTTP-виконавець.
    public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken) =>
        runner.RunAsync(
            Id,
            request,
            async ct =>
            {
                var key = options.Value.ApiKey;
                if (!options.Value.Enabled || string.IsNullOrWhiteSpace(key))
                    return new(Id, ProviderStatus.NotConfigured, ProviderFailure.NotConfigured);
                var query =
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"https://api.openweathermap.org/data/2.5/forecast?lat={request.Coordinates.Latitude:F4}&lon={request.Coordinates.Longitude:F4}"
                    )
                    + "&units=metric&lang=uk&appid="
                    + Uri.EscapeDataString(key);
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
