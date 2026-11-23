namespace MeteoAgregat.Infrastructure.Persistence.Entities;

public sealed class Location
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? GeocodingProvider
    {
        get; set;
    }
    public string? ExternalId
    {
        get; set;
    }
    public string CoordinateKey { get; set; } = string.Empty;
    public string? Name
    {
        get; set;
    }
    public string? AdminRegion
    {
        get; set;
    }
    public string? CountryCode
    {
        get; set;
    }
    public string? Country
    {
        get; set;
    }
    public decimal Latitude
    {
        get; set;
    }
    public decimal Longitude
    {
        get; set;
    }
    public string? TimeZoneId
    {
        get; set;
    }
    public string? TimeZoneSource
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
