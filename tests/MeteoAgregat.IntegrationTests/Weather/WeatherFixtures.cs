using System.Text.Json;
using System.Text.Json.Nodes;
using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.IntegrationTests.Weather;

internal static class WeatherFixtures
{
    public static readonly DateTimeOffset Now = new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    public static byte[] For(WeatherProviderId id) =>
        id switch
        {
            WeatherProviderId.OpenMeteo => OpenMeteo(),
            WeatherProviderId.OpenWeather => OpenWeather(),
            WeatherProviderId.MetNorway => MetNorway(),
            WeatherProviderId.WeatherApi => WeatherApi(),
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };

    public static byte[] WeatherApi(int days = 3) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                location = new
                {
                    lat = 50.4546,
                    lon = 30.5238,
                    tz_id = "Europe/Kyiv",
                },
                forecast = new
                {
                    forecastday = Enumerable
                        .Range(0, days)
                        .Select(d => new
                        {
                            date = Now.AddDays(d).ToString("yyyy-MM-dd"),
                            hour = Enumerable
                                .Range(0, 24)
                                .Select(h => new
                                {
                                    time_epoch = new DateTimeOffset(
                                        2026,
                                        11,
                                        8 + d,
                                        h,
                                        0,
                                        0,
                                        TimeSpan.FromHours(2)
                                    ).ToUnixTimeSeconds(),
                                    time = $"2026-11-{8 + d:00} {h:00}:00",
                                    temp_c = 5.25,
                                    feelslike_c = 3.1,
                                    wind_kph = 18.0,
                                    humidity = 60,
                                    cloud = 0,
                                    pressure_mb = 1013.25,
                                    vis_km = 20.0,
                                    condition = new
                                    {
                                        code = 1000
                                    },
                                    is_day = h is >= 7 and < 17 ? 1 : 0,
                                }),
                        }),
                },
            }
        );

    public static byte[] OpenMeteo(long[]? timestamps = null)
    {
        timestamps ??= [Now.ToUnixTimeSeconds(), Now.AddHours(1).ToUnixTimeSeconds()];
        double[] Repeat(double value) => Enumerable.Repeat(value, timestamps.Length).ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                latitude = 50.4546,
                longitude = 30.5238,
                timezone = "Europe/Kyiv",
                utc_offset_seconds = 7200,
                hourly_units = new
                {
                    time = "unixtime",
                    temperature_2m = "°C",
                    apparent_temperature = "°C",
                    wind_speed_10m = "m/s",
                    relative_humidity_2m = "%",
                    cloud_cover = "%",
                    pressure_msl = "hPa",
                    visibility = "m",
                    weather_code = "wmo code",
                    is_day = "",
                },
                hourly = new
                {
                    time = timestamps,
                    temperature_2m = Repeat(5.25),
                    apparent_temperature = Repeat(3.1),
                    wind_speed_10m = Repeat(0),
                    relative_humidity_2m = Repeat(60),
                    cloud_cover = Repeat(0),
                    pressure_msl = Repeat(1013.25),
                    visibility = Repeat(20000),
                    weather_code = Repeat(0),
                    is_day = Repeat(1),
                },
            }
        );
    }

    public static byte[] OpenWeather(int count = 3) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                cod = "200",
                cnt = count,
                city = new
                {
                    coord = new
                    {
                        lat = 50.4546,
                        lon = 30.5238
                    },
                    timezone = 7200
                },
                list = Enumerable
                    .Range(0, count)
                    .Select(i => new
                    {
                        dt = Now.AddHours(3 * i).ToUnixTimeSeconds(),
                        dt_txt = "not used as UTC proof",
                        main = new
                        {
                            temp = 5.25,
                            feels_like = 3.1,
                            pressure = 1013.25,
                            sea_level = 1013.25,
                            grnd_level = 985,
                            humidity = 60,
                        },
                        wind = new
                        {
                            speed = 0,
                            gust = 100
                        },
                        clouds = new
                        {
                            all = 0
                        },
                        visibility = 10000,
                        weather = new[]
                        {
                            new
                            {
                                id = 800,
                                description = "fixture only",
                                icon = "01d",
                            },
                        },
                        sys = new
                        {
                            pod = "d"
                        },
                    }),
            }
        );

    public static byte[] MetNorway() =>
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                type = "Feature",
                geometry = new
                {
                    type = "Point",
                    coordinates = new[] { 30.5238, 50.4546, 100 }
                },
                properties = new
                {
                    meta = new
                    {
                        updated_at = Now.AddHours(-1).ToString("O"),
                        units = new
                        {
                            air_temperature = "celsius",
                            wind_speed = "m/s",
                            relative_humidity = "%",
                            cloud_area_fraction = "%",
                            air_pressure_at_sea_level = "hPa",
                            precipitation_amount = "mm",
                        },
                    },
                    timeseries = new[] { 0, 1, 2, 8, 14 }.Select(
                        (hour, i) =>
                            new
                            {
                                time = Now.AddHours(hour).ToString("O"),
                                data = new Dictionary<string, object>
                                {
                                    ["instant"] = new
                                    {
                                        details = new
                                        {
                                            air_temperature = 5.25,
                                            wind_speed = 0,
                                            relative_humidity = 60,
                                            cloud_area_fraction = 0,
                                            air_pressure_at_sea_level = 1013.25,
                                        },
                                    },
                                    [i < 2 ? "next_1_hours" : "next_6_hours"] = new
                                    {
                                        summary = new
                                        {
                                            symbol_code = i < 2 ? "clearsky_day" : "rain_night"
                                        },
                                        details = new
                                        {
                                            precipitation_amount = 0.2
                                        },
                                    },
                                },
                            }
                    ),
                },
            }
        );

    public static byte[] Edit(byte[] body, Action<JsonNode> edit)
    {
        var node = JsonNode.Parse(body)!;
        edit(node);
        return JsonSerializer.SerializeToUtf8Bytes(node);
    }
}
