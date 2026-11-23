namespace MeteoAgregat.Infrastructure.Geocoding;

public sealed class GeocodingOptions
{
    public int TimeoutSeconds { get; set; } = 5;
    public int CacheSeconds { get; set; } = 300;
    public int CacheCapacity { get; set; } = 128;
    public int MaxResponseBytes { get; set; } = 1048576;
}
