using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders;

namespace MeteoAgregat.UnitTests;

public sealed class WeatherNormalizationTests
{
    private readonly WeatherNormalizer normalizer = new(new());

    [Theory]
    [InlineData(273.15, WeatherMetric.Temperature, "K", 0)]
    [InlineData(32, WeatherMetric.FeelsLike, "fahrenheit", 0)]
    [InlineData(-40, WeatherMetric.Temperature, "°F", -40)]
    [InlineData(36, WeatherMetric.WindSpeed, "km/h", 10)]
    [InlineData(10, WeatherMetric.WindSpeed, "mph", 4.4704)]
    [InlineData(10, WeatherMetric.WindSpeed, "kn", 5.144444444444444)]
    [InlineData(101325, WeatherMetric.SeaLevelPressure, "Pa", 1013.25)]
    [InlineData(1.25, WeatherMetric.Visibility, "km", 1250)]
    [InlineData(1, WeatherMetric.Visibility, "miles", 1609.344)]
    [InlineData(0.5, WeatherMetric.Humidity, "fraction", 50)]
    [InlineData(0.5, WeatherMetric.CloudCover, "%", 0.5)]
    [InlineData(0, WeatherMetric.Temperature, "celsius", 0)]
    [InlineData(0, WeatherMetric.WindSpeed, "m/s", 0)]
    public void DeclaredUnitsAreConvertedWithoutDisplayRounding(
        double raw,
        WeatherMetric metric,
        string unit,
        double expected
    )
    {
        var result = normalizer.Normalize(raw, metric, unit);
        Assert.Equal(MetricQuality.Available, result.Quality);
        Assert.Equal(expected, result.Value!.Value, 10);
    }

    [Theory]
    [InlineData(-100, WeatherMetric.Temperature, "°C")]
    [InlineData(70, WeatherMetric.Temperature, "°C")]
    [InlineData(-130, WeatherMetric.FeelsLike, "°C")]
    [InlineData(100, WeatherMetric.FeelsLike, "°C")]
    [InlineData(150, WeatherMetric.WindSpeed, "m/s")]
    [InlineData(0, WeatherMetric.Humidity, "%")]
    [InlineData(100, WeatherMetric.CloudCover, "%")]
    [InlineData(800, WeatherMetric.SeaLevelPressure, "hPa")]
    [InlineData(1100, WeatherMetric.SeaLevelPressure, "hPa")]
    [InlineData(200000, WeatherMetric.Visibility, "m")]
    public void ExactSanityBoundariesAreValid(double raw, WeatherMetric metric, string unit) =>
        Assert.Equal(MetricQuality.Available, normalizer.Normalize(raw, metric, unit).Quality);

    [Theory]
    [InlineData(-100.01, WeatherMetric.Temperature, "°C")]
    [InlineData(70.01, WeatherMetric.Temperature, "°C")]
    [InlineData(-130.01, WeatherMetric.FeelsLike, "°C")]
    [InlineData(100.01, WeatherMetric.FeelsLike, "°C")]
    [InlineData(-0.01, WeatherMetric.WindSpeed, "m/s")]
    [InlineData(150.01, WeatherMetric.WindSpeed, "m/s")]
    [InlineData(-0.01, WeatherMetric.Humidity, "%")]
    [InlineData(100.01, WeatherMetric.CloudCover, "%")]
    [InlineData(799.99, WeatherMetric.SeaLevelPressure, "hPa")]
    [InlineData(1100.01, WeatherMetric.SeaLevelPressure, "hPa")]
    [InlineData(-1, WeatherMetric.Visibility, "m")]
    [InlineData(200001, WeatherMetric.Visibility, "m")]
    public void InvalidMetricIsNullAndIsNotConfusedWithMissing(double raw, WeatherMetric metric, string unit)
    {
        var value = normalizer.Normalize(raw, metric, unit);
        Assert.Null(value.Value);
        Assert.Equal(MetricQuality.Invalid, value.Quality);
    }

    [Fact]
    public void MissingNonFiniteUnknownUnitsAndConfiguredBoundsRemainDistinct()
    {
        Assert.Equal(MetricQuality.Missing, normalizer.Normalize(null, WeatherMetric.Temperature, "°C").Quality);
        foreach (var raw in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            Assert.Equal(MetricQuality.Invalid, normalizer.Normalize(raw, WeatherMetric.Temperature, "°C").Quality);
        Assert.Equal(MetricQuality.UnknownUnit, normalizer.Normalize(10, WeatherMetric.Temperature, "unknown").Quality);
        Assert.Null(normalizer.Normalize(10, WeatherMetric.Temperature, null).Value);
        var strict = new WeatherNormalizer(new()
        {
            MaxTemperatureC = 50
        });
        Assert.Equal(MetricQuality.Invalid, strict.Normalize(60, WeatherMetric.Temperature, "°C").Quality);
        Assert.Equal(MetricQuality.Available, normalizer.Normalize(60, WeatherMetric.Temperature, "°C").Quality);
    }

    [Theory]
    [InlineData(0, WeatherCondition.Clear)]
    [InlineData(2, WeatherCondition.PartlyCloudy)]
    [InlineData(3, WeatherCondition.Cloudy)]
    [InlineData(48, WeatherCondition.Fog)]
    [InlineData(57, WeatherCondition.Drizzle)]
    [InlineData(67, WeatherCondition.Rain)]
    [InlineData(77, WeatherCondition.Snow)]
    [InlineData(86, WeatherCondition.Snow)]
    [InlineData(99, WeatherCondition.Thunderstorm)]
    [InlineData(999, WeatherCondition.Unknown)]
    public void WmoCategoriesAreExplicit(int code, WeatherCondition expected) =>
        Assert.Equal(expected, WeatherConditionMapper.FromWmo(code));

    [Theory]
    [InlineData(232, WeatherCondition.Thunderstorm)]
    [InlineData(321, WeatherCondition.Drizzle)]
    [InlineData(511, WeatherCondition.Rain)]
    [InlineData(622, WeatherCondition.Snow)]
    [InlineData(741, WeatherCondition.Fog)]
    [InlineData(800, WeatherCondition.Clear)]
    [InlineData(802, WeatherCondition.PartlyCloudy)]
    [InlineData(804, WeatherCondition.Cloudy)]
    [InlineData(781, WeatherCondition.Unknown)]
    [InlineData(299, WeatherCondition.Unknown)]
    public void OpenWeatherCategoriesDoNotAverageOrGuessCodes(int code, WeatherCondition expected) =>
        Assert.Equal(expected, WeatherConditionMapper.FromOpenWeather(code));

    [Theory]
    [InlineData("clearsky_day", WeatherCondition.Clear, true)]
    [InlineData("fair_night", WeatherCondition.PartlyCloudy, false)]
    [InlineData("cloudy", WeatherCondition.Cloudy, null)]
    [InlineData("fog_polartwilight", WeatherCondition.Fog, null)]
    [InlineData("heavyrainshowers_day", WeatherCondition.Rain, true)]
    [InlineData("lightsleet_night", WeatherCondition.Snow, false)]
    [InlineData("snow", WeatherCondition.Snow, null)]
    [InlineData("lightssleetshowersandthunder_night", WeatherCondition.Thunderstorm, false)]
    [InlineData("lightssnowshowersandthunder_day", WeatherCondition.Thunderstorm, true)]
    public void MetPeriodSymbolsPreserveDayNightAndDocumentedAliases(string code, WeatherCondition expected, bool? day)
    {
        var result = WeatherConditionMapper.FromMetNorway(code);
        Assert.Equal(expected, result.Condition);
        Assert.Equal(day, result.IsDay);
        Assert.Equal(code, result.SafeCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("untrusted-secret-value")]
    [InlineData("rain_fake")]
    [InlineData("rain_day_extra")]
    public void UnknownSymbolDoesNotEchoUntrustedText(string? code)
    {
        var result = WeatherConditionMapper.FromMetNorway(code);
        Assert.Equal(WeatherCondition.Unknown, result.Condition);
        Assert.Null(result.SafeCode);
        Assert.Null(result.IsDay);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("MeteoAgregat/0.1", false)]
    [InlineData("MeteoAgregat/0.1 contact@example.com", false)]
    [InlineData("MeteoAgregat/0.1 (https://example.com/)", false)]
    [InlineData("MeteoAgregat/0.1 (https://localhost/)", false)]
    [InlineData("MeteoAgregat/0.1 (https://www.met.no/)", true)]
    [InlineData("MeteoAgregat/0.1\r\nInjected: header", false)]
    public void MetIdentificationRejectsMissingContactPlaceholdersAndHeaderInjection(string? userAgent, bool valid) =>
        Assert.Equal(valid, new MetNorwayOptions { UserAgent = userAgent }.HasValidIdentification());
}
