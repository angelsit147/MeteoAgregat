using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Можливості джерел задають підтримані показники, горизонти й відомості про атрибуцію.
public static class WeatherCapabilities
{
    private static readonly IReadOnlySet<WeatherMetric> All = Enum.GetValues<WeatherMetric>().ToFrozenSet();
    public static readonly ProviderCapabilities OpenMeteo = new(
        All,
        false,
        true,
        7,
        "1h",
        "Open-Meteo (CC BY 4.0); data normalized by MeteoAgregat",
        "https://open-meteo.com/",
        "https://creativecommons.org/licenses/by/4.0/"
    );
    public static readonly ProviderCapabilities OpenWeather = new(
        All,
        false,
        false,
        5,
        "3h",
        "OpenWeather; data normalized by MeteoAgregat",
        "https://openweathermap.org/"
    );
    public static readonly ProviderCapabilities MetNorway = new(
        new[]
        {
            WeatherMetric.Temperature,
            WeatherMetric.WindSpeed,
            WeatherMetric.Humidity,
            WeatherMetric.CloudCover,
            WeatherMetric.SeaLevelPressure,
            WeatherMetric.FeelsLike,
        }.ToFrozenSet(),
        true,
        false,
        9,
        "actual timestamps: typically 1h and 6h",
        "MET Norway (CC BY 4.0); data normalized by MeteoAgregat",
        "https://www.met.no/",
        "https://creativecommons.org/licenses/by/4.0/",
        OptionalInstantMetrics: new[] { WeatherMetric.FeelsLike }.ToFrozenSet()
    );

    public static ProviderCapabilities ForWeatherApi(int days) =>
        new(
            Enum.GetValues<WeatherMetric>().Where(m => m != WeatherMetric.SeaLevelPressure).ToFrozenSet(),
            false,
            true,
            days,
            "hourly; requested local calendar dates, not rolling 72 hours",
            "WeatherAPI.com — normalized by MeteoAgregat",
            "https://www.weatherapi.com/",
            TermsUrl: "https://www.weatherapi.com/terms.aspx",
            MaxForecastCacheMinutes: 1440,
            UsageNotes: "Credit WeatherAPI.com. Free: 3 calendar dates; configure 5 only with an entitled plan. Forecasts are informational; consult official services for safety-critical decisions. pressure_mb vertical reference is unconfirmed and excluded from sea-level pressure."
        );
}

// Спільне відображення перевіряє координати, часові мітки та придатність точок джерела.
internal sealed class ForecastMapping(
    WeatherProviderId id,
    ProviderCapabilities capabilities,
    WeatherRequest request,
    WeatherNormalizer normalizer,
    DateTimeOffset now,
    int maxPoints
)
{
    private readonly Dictionary<DateTimeOffset, NormalizedForecastPoint> points = [];
    private readonly List<ForecastPeriod> periods = [];
    private readonly HashSet<(DateTimeOffset Start, DateTimeOffset End)> periodKeys = [];
    private readonly Dictionary<string, int> warnings = [];
    private readonly HashSet<DateTimeOffset> duplicateTimes = [];

    public void Warn(string code) => warnings[code] = warnings.GetValueOrDefault(code) + 1;

    public PointMapping Point(DateTimeOffset at) => new(at, capabilities, normalizer, Warn);

    public DateTimeOffset? Timestamp(JsonElement raw)
    {
        DateTimeOffset value;
        if (raw.ValueKind == JsonValueKind.Number && raw.TryGetInt64(out var unix))
        {
            try
            {
                value = DateTimeOffset.FromUnixTimeSeconds(unix);
            }
            catch (ArgumentOutOfRangeException)
            {
                Warn("invalid_timestamp");
                return null;
            }
        }
        else if (!TryIso(raw.Text(), out value))
        {
            Warn("invalid_timestamp");
            return null;
        }

        if (value < now.AddHours(-48) || value > now.AddDays(16))
        {
            Warn("timestamp_out_of_range");
            return null;
        }

        return value.ToUniversalTime();
    }

    public bool Contains(DateTimeOffset at)
    {
        if (!points.ContainsKey(at))
            return false;
        Warn("duplicate_timestamp");
        // Повторні часові мітки фіксуються для подальшого виключення неоднозначних точок.
        duplicateTimes.Add(at);
        return true;
    }

    public void Add(PointMapping point) => points.Add(point.At, point.Build());

    public void AddPeriod(ForecastPeriod period)
    {
        if (!periodKeys.Add((period.StartAtUtc, period.EndAtUtc)))
            Warn("duplicate_period");
        else
            periods.Add(period);
    }

    public Coordinates Grid(JsonElement latitude, JsonElement longitude)
    {
        if (
            latitude.ValueKind != JsonValueKind.Number
            || !latitude.TryGetDecimal(out var lat)
            || longitude.ValueKind != JsonValueKind.Number
            || !longitude.TryGetDecimal(out var lon)
        )
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        Coordinates grid;
        try
        {
            grid = new(lat, lon);
        }
        catch (LocationException)
        {
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        }

        // Відстань за формулою гаверсинуса перевіряє географічну відповідність погодної сітки.
        var lat1 = (double)request.Coordinates.Latitude * Math.PI / 180;
        var lat2 = (double)grid.Latitude * Math.PI / 180;
        var dLat = lat2 - lat1;
        var dLon = (double)(grid.Longitude - request.Coordinates.Longitude) * Math.PI / 180;
        var a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(dLon / 2), 2);
        var distance = 6371 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
        if (distance > 100)
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        return grid;
    }

    public IEnumerable<JsonElement> Rows(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > maxPoints)
            throw new WeatherProviderException(ProviderFailure.InvalidPayload);
        return array.EnumerateArray();
    }

    public ProviderResult Finish(Coordinates grid, string? zone, ForecastSourceMetadata source)
    {
        var ordered = points.Values.OrderBy(x => x.ValidAtUtc).ToArray();
        var useful =
            ordered.Any(p =>
                p.Quality.Any(q =>
                    q.Key != WeatherMetric.IsDay && q.Value is MetricQuality.Available or MetricQuality.LowerBound
                )
            ) || periods.Any(p => p.Quality == MetricQuality.Available);
        if (!useful)
            return ProviderResult.Fail(id, ProviderFailure.NoUsableData, source.HttpStatusCode);
        if (capabilities.IanaTimeZone && zone is null)
            Warn("missing_time_zone");
        if (!source.CachePersisted)
            Warn("cache_not_persisted");
        var partial =
            warnings.Count != 0
            || ordered.Any(p =>
                capabilities.InstantMetrics.Any(m =>
                    p.Quality[m] is not (MetricQuality.Available or MetricQuality.LowerBound)
                    && !(
                        p.Quality[m] == MetricQuality.Missing
                        && capabilities.OptionalInstantMetrics?.Contains(m) == true
                    )
                )
            )
            || periods.Any(p => p.Quality != MetricQuality.Available);
        return new(
            id,
            partial ? ProviderStatus.Partial : ProviderStatus.Success,
            ProviderFailure.None,
            new(
                id,
                request.Coordinates,
                grid,
                zone,
                source,
                capabilities,
                ordered,
                periods.OrderBy(p => p.StartAtUtc).ThenBy(p => p.EndAtUtc).ToArray(),
                new ReadOnlyDictionary<string, int>(warnings),
                request.AltitudeMeters
            )
            {
                DuplicateTimes = duplicateTimes.Order().ToArray(),
            },
            source.HttpStatusCode
        );
    }

    public static bool TryIso(string? text, out DateTimeOffset value)
    {
        value = default;
        if (
            text is null
            || text.Length > 40
            || !(text.EndsWith('Z') || text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':')
        )
            return false;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    public static string? IanaZone(JsonElement raw)
    {
        var id = raw.Text();
        return IanaTimeZone.Validate(id);
    }
}

internal sealed class PointMapping(
    DateTimeOffset at,
    ProviderCapabilities capabilities,
    WeatherNormalizer normalizer,
    Action<string> warn
)
{
    public DateTimeOffset At { get; } = at;

    private readonly Dictionary<WeatherMetric, double?> values = [];
    private readonly Dictionary<WeatherMetric, MetricQuality> quality = Enum.GetValues<WeatherMetric>()
        .ToDictionary(
            m => m,
            m => capabilities.InstantMetrics.Contains(m) ? MetricQuality.Missing : MetricQuality.Unsupported
        );
    private WeatherCondition? condition;
    private bool? day;
    private string? code;

    public string? PressureSource
    {
        get; set;
    }

    private PrecipitationChance? precipitation;

    public void Precipitation(
        WeatherProviderId provider,
        PrecipitationEvent weatherEvent,
        JsonElement raw,
        DateTimeOffset? start,
        DateTimeOffset? end,
        bool fraction = false,
        bool validUnit = true
    )
    {
        double? percent = null;
        var state = MetricQuality.Missing;
        if (!raw.IsMissing())
        {
            if (!validUnit)
                state = MetricQuality.UnknownUnit;
            else if (raw.TryNumber(out var value) && value >= 0 && value <= (fraction ? 1 : 100))
            {
                percent = fraction ? value * 100 : value;
                state = MetricQuality.Available;
            }
            else
                state = MetricQuality.Invalid;
        }

        precipitation = new(provider, weatherEvent, percent, state, start, end);
    }

    public void Scalar(WeatherMetric metric, JsonElement raw, string? unit)
    {
        var hasNumber = raw.TryNumber(out var number);
        var value = normalizer.Normalize(hasNumber ? number : null, metric, unit, !hasNumber && !raw.IsMissing());
        values[metric] = value.Value;
        quality[metric] = value.Quality;
        if (value.Quality is MetricQuality.Invalid or MetricQuality.UnknownUnit)
            warn("invalid_metric");
    }

    public MetricQuality Quality(WeatherMetric metric) => quality[metric];

    public void Incompatible(WeatherMetric metric) => quality[metric] = MetricQuality.Incompatible;

    // Гранична видимість джерела позначається нижньою межею, а не точним значенням.
    public void VisibilityCap(double cap)
    {
        if (values.GetValueOrDefault(WeatherMetric.Visibility) > cap)
        {
            values[WeatherMetric.Visibility] = null;
            quality[WeatherMetric.Visibility] = MetricQuality.Invalid;
            warn("invalid_metric");
        }

        if (
            values.GetValueOrDefault(WeatherMetric.Visibility) == cap
            && quality[WeatherMetric.Visibility] == MetricQuality.Available
        )
            quality[WeatherMetric.Visibility] = MetricQuality.LowerBound;
    }

    public void Condition(JsonElement raw, Func<int, WeatherCondition> map)
    {
        if (raw.IsMissing())
            return;
        quality[WeatherMetric.Condition] = MetricQuality.Invalid;
        if (raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var numeric) && numeric is >= 0 and <= 9999)
        {
            condition = map(numeric);
            code = numeric.ToString(CultureInfo.InvariantCulture);
            if (condition != WeatherCondition.Unknown)
                quality[WeatherMetric.Condition] = MetricQuality.Available;
        }

        if (quality[WeatherMetric.Condition] == MetricQuality.Invalid)
            warn("invalid_condition");
    }

    public void Day(JsonElement raw, bool pod = false)
    {
        if (raw.IsMissing())
            return;
        day = pod
            ? raw.Text() switch
            {
                "d" => true,
                "n" => false,
                _ => null,
            }
            : raw.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when raw.TryGetInt32(out var n) => n switch
                {
                    0 => false,
                    1 => true,
                    _ => null,
                },
                _ => null,
            };
        quality[WeatherMetric.IsDay] = day.HasValue ? MetricQuality.Available : MetricQuality.Invalid;
        if (day is null)
            warn("invalid_day_flag");
    }

    public NormalizedForecastPoint Build() =>
        new(
            At,
            values.GetValueOrDefault(WeatherMetric.Temperature),
            values.GetValueOrDefault(WeatherMetric.FeelsLike),
            values.GetValueOrDefault(WeatherMetric.WindSpeed),
            values.GetValueOrDefault(WeatherMetric.Humidity),
            values.GetValueOrDefault(WeatherMetric.CloudCover),
            values.GetValueOrDefault(WeatherMetric.SeaLevelPressure),
            values.GetValueOrDefault(WeatherMetric.Visibility),
            condition,
            day,
            code,
            new ReadOnlyDictionary<WeatherMetric, MetricQuality>(quality),
            PressureSource
        )
        {
            Precipitation = precipitation,
        };
}
