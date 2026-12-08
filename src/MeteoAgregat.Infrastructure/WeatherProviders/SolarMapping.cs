using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Час сходу й заходу Сонця узгоджується з місцевою датою без числової агрегації.
internal static class SolarMapping
{
    public static SolarDay[] OpenMeteo(OpenMeteoPayload dto, Coordinates coordinates)
    {
        var id = ForecastMapping.IanaZone(dto.Timezone);
        var times = dto.Daily.Get("time");
        if (
            id is null
            || times.ValueKind != JsonValueKind.Array
            || times.GetArrayLength() > 16
            || dto.UtcOffsetSeconds.ValueKind != JsonValueKind.Number
            || !dto.UtcOffsetSeconds.TryGetInt32(out var offset)
            || Math.Abs((long)offset) > 86400
        )
            return [];
        var rows = new List<SolarDay>();
        for (var i = 0; i < times.GetArrayLength(); i++)
        {
            var epoch = Epoch(times.At(i));
            if (epoch is null)
                continue;

            var date = DateOnly.FromDateTime(epoch.Value.AddSeconds(offset).DateTime);
            DateTimeOffset? Event(string name)
            {
                if (dto.DailyUnits.Get(name).Text() != "unixtime")
                    return null;
                var at = Epoch(dto.Daily.Get(name).At(i));
                return
                    at is not null
                    && DateOnly.FromDateTime(
                        TimeZoneInfo.ConvertTime(at.Value, TimeZoneInfo.FindSystemTimeZoneById(id)).DateTime
                    ) == date
                    ? at
                    : null;
            }

            var day = new SolarDay(
                date,
                Event("sunrise"),
                Event("sunset"),
                WeatherProviderId.OpenMeteo,
                coordinates,
                id
            );
            rows.Add(day.IsValid() ? day : day with
            {
                SunriseAtUtc = null,
                SunsetAtUtc = null
            });
        }

        return rows.ToArray();
    }

    public static SolarDay? WeatherApi(JsonElement astro, DateOnly date, Coordinates coordinates, string? id)
    {
        if (id is null)
            return null;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(id);
        DateTimeOffset? Event(string field)
        {
            if (
                !TimeOnly.TryParseExact(
                    astro.Get(field).Text(),
                    "hh:mm tt",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var time
                )
            )
                return null;
            var local = date.ToDateTime(time, DateTimeKind.Unspecified);

            // Неоднозначний або відсутній місцевий час астрономічної події не домислюється.
            if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
                return null;
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        }

        var day = new SolarDay(date, Event("sunrise"), Event("sunset"), WeatherProviderId.WeatherApi, coordinates, id);
        return day.IsValid() ? day : day with
        {
            SunriseAtUtc = null,
            SunsetAtUtc = null
        };
    }

    private static DateTimeOffset? Epoch(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var epoch))
            return null;
        try
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(epoch);
            return at.Year is >= 1900 and <= 2200 ? at : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
