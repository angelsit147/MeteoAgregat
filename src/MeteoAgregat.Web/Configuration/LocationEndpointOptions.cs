namespace MeteoAgregat.Web.Configuration;

public sealed class LocationEndpointOptions
{
    public int RequestsPerMinute { get; set; } = 60;
}
