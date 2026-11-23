namespace MeteoAgregat.Core.Weather;

public enum WeatherCondition
{
    Unknown,
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Drizzle,
    Rain,
    Snow,
    Thunderstorm,
}

public enum ForecastStatus
{
    Complete,
    Partial,
    Degraded,
}
