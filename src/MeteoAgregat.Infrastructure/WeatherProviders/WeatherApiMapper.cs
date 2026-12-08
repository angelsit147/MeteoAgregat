using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Weather;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Погодинні й добові дані WeatherAPI перетворюються без домислювання несумісних показників.
public sealed class WeatherApiMapper(
    WeatherNormalizer normalizer,
    TimeProvider clock,
    IOptions<WeatherHttpOptions> limits,
    IOptions<WeatherApiOptions> options
)
{
    public ProviderResult Map(byte[] body, WeatherRequest request, ForecastSourceMetadata source)
    {
        using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
        var root = json.RootElement;
        if (WeatherApiErrors.Classify(root.Get("error")) is { } failure)
            throw new WeatherProviderException(failure, source.HttpStatusCode);
        var capabilities = WeatherCapabilities.ForWeatherApi(options.Value.ForecastDays);
        var map = new ForecastMapping(
            WeatherProviderId.WeatherApi,
            capabilities,
            request,
            normalizer,
            clock.GetUtcNow(),
            limits.Value.MaxPoints
        );
        var location = root.Get("location");
        var grid = map.Grid(location.Get("lat"), location.Get("lon"));
        var zone = ForecastMapping.IanaZone(location.Get("tz_id"));
        var timeZone = zone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(zone);
        DateOnly? firstDate = timeZone is null
            ? null
            : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(source.DownloadedAtUtc, timeZone).DateTime);
        var days = root.Get("forecast").Get("forecastday");
        if (days.ValueKind != JsonValueKind.Array || days.GetArrayLength() > 14)
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        var count = 0;
        var solar = new List<SolarDay>();
        foreach (var day in days.EnumerateArray())
        {
            if (
                !DateOnly.TryParseExact(
                    day.Get("date").Text(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date
                )
            )
            {
                map.Warn("invalid_calendar_date");
                continue;
            }

            // Горизонт WeatherAPI обмежується місцевими календарними датами, а не ковзними годинами.
            firstDate ??= date;
            if (date < firstDate || date >= firstDate.Value.AddDays(options.Value.ForecastDays))
            {
                map.Warn("outside_requested_calendar_dates");
                continue;
            }

            if (SolarMapping.WeatherApi(day.Get("astro"), date, request.Coordinates, zone) is { } sun)
                solar.Add(sun);
            foreach (var hour in map.Rows(day.Get("hour")))
            {
                if (++count > limits.Value.MaxPoints)
                    throw new WeatherProviderException(ProviderFailure.InvalidPayload);
                var epoch = hour.Get("time_epoch");
                if (epoch.ValueKind != JsonValueKind.Number)
                {
                    map.Warn("invalid_timestamp");
                    continue;
                }

                var at = map.Timestamp(epoch);
                if (at is null)
                    continue;
                if (
                    timeZone is not null
                    && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at.Value, timeZone).DateTime) != date
                )
                {
                    map.Warn("timestamp_calendar_date_mismatch");
                    continue;
                }

                if (map.Contains(at.Value))
                    continue;
                var point = map.Point(at.Value);
                point.Scalar(WeatherMetric.Temperature, hour.Get("temp_c"), "C");
                point.Scalar(WeatherMetric.FeelsLike, hour.Get("feelslike_c"), "C");
                point.Scalar(WeatherMetric.WindSpeed, hour.Get("wind_kph"), "km/h");
                point.Scalar(WeatherMetric.Humidity, hour.Get("humidity"), "%");
                point.Scalar(WeatherMetric.CloudCover, hour.Get("cloud"), "%");
                point.Scalar(WeatherMetric.Visibility, hour.Get("vis_km"), "km");

                // Тиск із непідтвердженим висотним рівнем не включається до тиску на рівні моря.
                if (!hour.Get("pressure_mb").IsMissing())
                    point.Incompatible(WeatherMetric.SeaLevelPressure);
                point.PressureSource = "pressure_mb: vertical reference unconfirmed; excluded";
                point.Condition(hour.Get("condition").Get("code"), WeatherConditionMapper.FromWeatherApi);
                point.Day(hour.Get("is_day"));
                point.Precipitation(
                    WeatherProviderId.WeatherApi,
                    PrecipitationEvent.Rain,
                    hour.Get("chance_of_rain"),
                    at.Value,
                    at.Value.AddHours(1)
                );
                map.Add(point);
            }
        }

        map.Warn("pressure_reference_unconfirmed");
        var result = map.Finish(grid, zone, source);
        return result.Forecast is { } forecast
            ? result with
            {
                Forecast = forecast with
                {
                    SolarDays = solar
                },
            }
            : result;
    }
}

// Помилки WeatherAPI розрізняють відмову доступу, обмеження тарифу й вичерпання квоти.
internal static class WeatherApiErrors
{
    public static ProviderFailure? Classify(JsonElement error)
    {
        var code = error.Get("code");
        if (code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var value))
            return null;
        return value switch
        {
            1002 or 2006 => ProviderFailure.Unauthorized,
            1003 or 1005 or 1006 => ProviderFailure.InvalidRequest,
            2007 => ProviderFailure.QuotaExceeded,
            2008 => ProviderFailure.Forbidden,
            2009 => ProviderFailure.PlanRestricted,
            _ => ProviderFailure.UpstreamUnavailable,
        };
    }

    public static ProviderFailure? Classify(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
            return Classify(document.RootElement.Get("error"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
