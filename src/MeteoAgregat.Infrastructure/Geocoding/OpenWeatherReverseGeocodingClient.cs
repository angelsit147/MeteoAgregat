using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Geocoding;

// Зворотне геокодування надає приблизний підпис, не замінюючи координат пристрою.
public sealed class OpenWeatherReverseGeocodingClient(
    HttpClient client,
    WeatherHttp http,
    IOptions<OpenWeatherOptions> credentials,
    IOptions<GeocodingOptions> limits
) : IReverseGeocodingProvider
{
    public async Task<LocationPreview?> LookupAsync(Coordinates coordinates, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!credentials.Value.Enabled || string.IsNullOrWhiteSpace(credentials.Value.ApiKey))
            throw new LocationException(LocationError.ProviderNotConfigured);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(limits.Value.TimeoutSeconds));

        var query =
            string.Create(
                CultureInfo.InvariantCulture,
                $"https://api.openweathermap.org/geo/1.0/reverse?lat={coordinates.Latitude}&lon={coordinates.Longitude}&limit=1&appid="
            ) + Uri.EscapeDataString(credentials.Value.ApiKey);
        using var message = new HttpRequestMessage(HttpMethod.Get, query);
        message.Headers.Accept.ParseAdd("application/json");
        try
        {
            // Зворотне геокодування використовує спільний обмежувач запитів OpenWeather.
            var response = await http.FetchAsync(client, WeatherProviderId.OpenWeather, message, deadline.Token);
            if (response.Body.Length > limits.Value.MaxResponseBytes)
                throw new LocationException(LocationError.InvalidProviderResponse);
            using var json = JsonDocument.Parse(response.Body, new JsonDocumentOptions { MaxDepth = 16 });
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > 1)
                throw new LocationException(LocationError.InvalidProviderResponse);
            if (json.RootElement.GetArrayLength() == 0)
                return null;

            // Приблизний підпис координат надається українською мовою, якщо назва доступна.
            var place = json.RootElement[0];
            var name = Text(place, "name", true);
            if (place.TryGetProperty("local_names", out var names))
                name = Text(names, "uk", false) ?? name;
            var region = Text(place, "state", false);
            var country = Text(place, "country", true)!;
            if (country.Length != 2 || !country.All(char.IsAsciiLetter))
                throw new LocationException(LocationError.InvalidProviderResponse);
            return new(name!, region, country.ToUpperInvariant());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new LocationException(LocationError.GeocodingTimeout);
        }
        catch (WeatherProviderException exception)
        {
            throw new LocationException(
                exception.Failure switch
                {
                    ProviderFailure.Unauthorized or ProviderFailure.Forbidden =>
                        LocationError.ProviderCredentialsRejected,
                    ProviderFailure.RateLimited or ProviderFailure.Busy => LocationError.ProviderRateLimited,
                    ProviderFailure.InvalidPayload or ProviderFailure.ResponseTooLarge =>
                        LocationError.InvalidProviderResponse,
                    _ => LocationError.GeocodingUnavailable,
                }
            );
        }
        catch (JsonException)
        {
            throw new LocationException(LocationError.InvalidProviderResponse);
        }
        catch (HttpRequestException)
        {
            throw new LocationException(LocationError.GeocodingUnavailable);
        }
        catch (IOException)
        {
            throw new LocationException(LocationError.GeocodingUnavailable);
        }
    }

    private static string? Text(JsonElement element, string key, bool required)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new LocationException(LocationError.InvalidProviderResponse);
        if (!element.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
                throw new LocationException(LocationError.InvalidProviderResponse);
            return null;
        }
        if (value.ValueKind != JsonValueKind.String)
            throw new LocationException(LocationError.InvalidProviderResponse);
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 200 || text.Any(char.IsControl))
            throw new LocationException(LocationError.InvalidProviderResponse);
        return text;
    }
}
