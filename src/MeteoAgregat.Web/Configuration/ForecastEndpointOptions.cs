namespace MeteoAgregat.Web.Configuration;

public sealed class ForecastEndpointOptions
{
    public int RequestsPerMinute { get; set; } = 30;
}
