using MeteoAgregat.Core.Locations;

namespace MeteoAgregat.Core.Weather.Aggregation;

// Єдина часова сітка узгоджує UTC-точки з календарними межами часової зони локації.
public static class TimeAligner
{
    // Горизонт охоплює п’ять календарних діб за місцевим часом, включно з поточною.
    public static ForecastGrid CreateGrid(LocationRef location, IReadOnlyList<ProviderResult> results, DateTimeOffset now)
    {
        // Часова зона локації має пріоритет над зонами, наданими джерелами.
        var candidates = new List<(string Id, string Source)>();
        if (IanaTimeZone.Validate(location.Location.TimeZoneId) is { } stored)
            candidates.Add((stored, "location"));
        foreach (var result in results.Where(r => r.IsSuccess).OrderBy(r => r.Provider))
            if (
                result.Forecast is { } forecast
                && forecast.Provider == result.Provider
                && forecast.RequestedCoordinates == location.Location.Coordinates
                && IanaTimeZone.Validate(forecast.TimeZoneId) is { } id
            )
                candidates.Add((id, result.Provider.ToString()));
        var selected = candidates.FirstOrDefault();
        var fallback = candidates.Count == 0;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(fallback ? "Etc/UTC" : selected.Id);
        // Розбіжність правил часових зон зберігається окремо від вибору зони.
        var conflict = candidates.Any(c => !zone.HasSameRules(TimeZoneInfo.FindSystemTimeZoneById(c.Id)));
        var localStart = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var end = StartOfDate(localStart.AddDays(5), zone);
        return new(
            new(fallback ? "Etc/UTC" : selected.Id, fallback ? "utcFallback" : selected.Source, fallback, conflict),
            localStart,
            now.ToUniversalTime(),
            end,
            Slots(now, end).ToArray()
        );
    }

    // Повна сітка місцевої доби враховує фактичні UTC-межі календарної дати.
    public static DateTimeOffset[] LocalDaySlots(DateOnly date, TimeZoneInfo zone) =>
        Slots(StartOfDate(date, zone), StartOfDate(date.AddDays(1), zone))
            .Select(at => TimeZoneInfo.ConvertTime(at, zone))
            .ToArray();

    private static IEnumerable<DateTimeOffset> Slots(DateTimeOffset start, DateTimeOffset end)
    {
        // Перша точка округлюється вгору до тригодинної UTC-сітки; кінцева межа виключена.
        var step = TimeSpan.FromHours(3).Ticks;
        var ticks = start.UtcTicks;
        var first = new DateTimeOffset(ticks % step == 0 ? ticks : ticks + step - ticks % step, TimeSpan.Zero);
        for (var at = first; at < end; at = at.AddHours(3))
            yield return at;
    }

    private static DateTimeOffset StartOfDate(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // Пропущена місцева північ зміщується до першої допустимої хвилини.
        for (var i = 0; zone.IsInvalidTime(local) && i < 2880; i++)
            local = local.AddMinutes(1);
        if (zone.IsInvalidTime(local))
            throw new InvalidOperationException("Unresolvable local calendar boundary.");
        // За неоднозначного місцевого часу вибирається раніша відповідна мить UTC.
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
