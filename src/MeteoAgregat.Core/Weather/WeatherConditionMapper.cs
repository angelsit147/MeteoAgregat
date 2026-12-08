namespace MeteoAgregat.Core.Weather;

// Коди метеорологічних джерел зводяться до спільних категорій погодних умов.
public static class WeatherConditionMapper
{
    public static WeatherCondition FromWeatherApi(int code) =>
        code switch
        {
            1000 => WeatherCondition.Clear,
            1003 => WeatherCondition.PartlyCloudy,
            1006 or 1009 => WeatherCondition.Cloudy,
            1030 or 1135 or 1147 => WeatherCondition.Fog,
            1072 or 1150 or 1153 or 1168 or 1171 => WeatherCondition.Drizzle,
            1063 or 1180 or 1183 or 1186 or 1189 or 1192 or 1195 or 1198 or 1201 or 1240 or 1243 or 1246 =>
                WeatherCondition.Rain,
            1066
            or 1069
            or 1114
            or 1117
            or 1204
            or 1207
            or 1210
            or 1213
            or 1216
            or 1219
            or 1222
            or 1225
            or 1237
            or 1249
            or 1252
            or 1255
            or 1258
            or 1261
            or 1264 => WeatherCondition.Snow,
            1087 or 1273 or 1276 or 1279 or 1282 => WeatherCondition.Thunderstorm,
            _ => WeatherCondition.Unknown,
        };

    public static WeatherCondition FromWmo(int code) =>
        code switch
        {
            0 => WeatherCondition.Clear,
            1 or 2 => WeatherCondition.PartlyCloudy,
            3 => WeatherCondition.Cloudy,
            45 or 48 => WeatherCondition.Fog,
            51 or 53 or 55 or 56 or 57 => WeatherCondition.Drizzle,
            61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => WeatherCondition.Rain,
            71 or 73 or 75 or 77 or 85 or 86 => WeatherCondition.Snow,
            95 or 96 or 99 => WeatherCondition.Thunderstorm,
            _ => WeatherCondition.Unknown,
        };

    public static WeatherCondition FromOpenWeather(int code) =>
        code switch
        {
            200 or 201 or 202 or 210 or 211 or 212 or 221 or 230 or 231 or 232 => WeatherCondition.Thunderstorm,
            300 or 301 or 302 or 310 or 311 or 312 or 313 or 314 or 321 => WeatherCondition.Drizzle,
            500 or 501 or 502 or 503 or 504 or 511 or 520 or 521 or 522 or 531 => WeatherCondition.Rain,
            600 or 601 or 602 or 611 or 612 or 613 or 615 or 616 or 620 or 621 or 622 => WeatherCondition.Snow,
            701 or 741 => WeatherCondition.Fog,
            800 => WeatherCondition.Clear,
            801 or 802 => WeatherCondition.PartlyCloudy,
            803 or 804 => WeatherCondition.Cloudy,
            _ => WeatherCondition.Unknown,
        };

    // Символьний код MET розбирається разом із суфіксом освітленості та ознакою грози.
    public static (WeatherCondition Condition, bool? IsDay, string? SafeCode) FromMetNorway(string? code)
    {
        if (code is null || code.Length > 64)
            return (WeatherCondition.Unknown, null, null);
        var parts = code.Split('_');
        if (parts.Length > 2 || parts.Length == 2 && parts[1] is not ("day" or "night" or "polartwilight"))
            return (WeatherCondition.Unknown, null, null);
        bool? day =
            parts.Length == 2
                ? parts[1] switch
                {
                    "day" => true,
                    "night" => false,
                    _ => null,
                }
                : null;
        var stem = parts[0];
        var condition = stem switch
        {
            "clearsky" => WeatherCondition.Clear,
            "fair" or "partlycloudy" => WeatherCondition.PartlyCloudy,
            "cloudy" => WeatherCondition.Cloudy,
            "fog" => WeatherCondition.Fog,
            _ => WeatherCondition.Unknown,
        };
        if (condition != WeatherCondition.Unknown)
            return (condition, day, code);
        var thunder = stem.EndsWith("andthunder", StringComparison.Ordinal);
        if (thunder)
            stem = stem[..^10];

        // Особливі написання MET узгоджуються перед вилученням ознак інтенсивності опадів.
        if (stem is "lightssleetshowers" or "lightssnowshowers")
            stem = "lights" + stem[7..];
        if (stem.EndsWith("showers", StringComparison.Ordinal))
            stem = stem[..^7];
        if (stem.StartsWith("light", StringComparison.Ordinal))
            stem = stem[5..];
        else if (stem.StartsWith("heavy", StringComparison.Ordinal))
            stem = stem[5..];
        condition = stem switch
        {
            "rain" => WeatherCondition.Rain,
            "sleet" or "snow" => WeatherCondition.Snow,
            _ => WeatherCondition.Unknown,
        };
        if (condition == WeatherCondition.Unknown)
            return (condition, null, null);
        return (thunder ? WeatherCondition.Thunderstorm : condition, day, code);
    }
}
