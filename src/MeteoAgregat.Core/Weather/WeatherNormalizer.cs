namespace MeteoAgregat.Core.Weather;

public sealed class WeatherNormalizationOptions
{
    public double MinTemperatureC { get; set; } = -100;
    public double MaxTemperatureC { get; set; } = 70;
    public double MinFeelsLikeC { get; set; } = -130;
    public double MaxFeelsLikeC { get; set; } = 100;
    public double MaxWindSpeedMs { get; set; } = 150;
    public double MinSeaLevelPressureHpa { get; set; } = 800;
    public double MaxSeaLevelPressureHpa { get; set; } = 1100;
    public double MaxVisibilityM { get; set; } = 200000;
}

public readonly record struct NormalizedValue(double? Value, MetricQuality Quality);

// Перетворення одиниць виконуються окремо від перевірки якості та фізичних меж.
public static class UnitConverter
{
    public static double KelvinToCelsius(double value) => value - 273.15;

    public static double FahrenheitToCelsius(double value) => (value - 32) * 5 / 9;

    public static double KilometresPerHourToMetresPerSecond(double value) => value / 3.6;

    public static double MilesPerHourToMetresPerSecond(double value) => value * 0.44704;

    public static double KnotsToMetresPerSecond(double value) => value * 0.5144444444444444;

    public static double PascalToHectopascal(double value) => value / 100;

    public static double KilometresToMetres(double value) => value * 1000;

    public static double MilesToMetres(double value) => value * 1609.344;
}

// Нормалізатор повертає нормалізоване значення та статус його якості.
public sealed class WeatherNormalizer(WeatherNormalizationOptions limits)
{
    public NormalizedValue Normalize(double? raw, WeatherMetric metric, string? unit, bool invalid = false)
    {
        // Некоректне значення відрізняється від відсутнього показника.
        if (invalid || raw.HasValue && !double.IsFinite(raw.Value))
            return new(null, MetricQuality.Invalid);
        if (raw is null)
            return new(null, MetricQuality.Missing);
        var value = raw.Value;
        // Показники приводяться до канонічних одиниць перед перевіркою допустимого діапазону.
        double? converted = (metric, unit?.Trim().ToLowerInvariant()) switch
        {
            (WeatherMetric.Temperature or WeatherMetric.FeelsLike, "°c" or "c" or "celsius") => value,
            (WeatherMetric.Temperature or WeatherMetric.FeelsLike, "k" or "kelvin") => UnitConverter.KelvinToCelsius(
                value
            ),
            (WeatherMetric.Temperature or WeatherMetric.FeelsLike, "°f" or "f" or "fahrenheit") =>
                UnitConverter.FahrenheitToCelsius(value),
            (WeatherMetric.WindSpeed, "m/s" or "ms") => value,
            (WeatherMetric.WindSpeed, "km/h" or "kmh") => UnitConverter.KilometresPerHourToMetresPerSecond(value),
            (WeatherMetric.WindSpeed, "mph") => UnitConverter.MilesPerHourToMetresPerSecond(value),
            (WeatherMetric.WindSpeed, "kn" or "knots") => UnitConverter.KnotsToMetresPerSecond(value),
            (WeatherMetric.Humidity or WeatherMetric.CloudCover, "%") => value,
            (WeatherMetric.Humidity or WeatherMetric.CloudCover, "fraction") => value * 100,
            (WeatherMetric.SeaLevelPressure, "hpa") => value,
            (WeatherMetric.SeaLevelPressure, "pa") => UnitConverter.PascalToHectopascal(value),
            (WeatherMetric.Visibility, "m") => value,
            (WeatherMetric.Visibility, "km") => UnitConverter.KilometresToMetres(value),
            (WeatherMetric.Visibility, "mi" or "miles") => UnitConverter.MilesToMetres(value),
            _ => null,
        };
        if (converted is null)
            return new(null, MetricQuality.UnknownUnit);
        // Фізичні межі перевіряються після перетворення одиниць вимірювання.
        var (min, max) = metric switch
        {
            WeatherMetric.Temperature => (limits.MinTemperatureC, limits.MaxTemperatureC),
            WeatherMetric.FeelsLike => (limits.MinFeelsLikeC, limits.MaxFeelsLikeC),
            WeatherMetric.WindSpeed => (0, limits.MaxWindSpeedMs),
            WeatherMetric.Humidity or WeatherMetric.CloudCover => (0, 100d),
            WeatherMetric.SeaLevelPressure => (limits.MinSeaLevelPressureHpa, limits.MaxSeaLevelPressureHpa),
            WeatherMetric.Visibility => (0, limits.MaxVisibilityM),
            _ => (double.NaN, double.NaN),
        };
        return double.IsFinite(converted.Value) && converted >= min && converted <= max
            ? new(converted, MetricQuality.Available)
            : new(null, MetricQuality.Invalid);
    }
}
