using System.Globalization;

namespace MeteoAgregat.Core.Locations;

// Канонічні координати забезпечують однакову ідентичність локації та ключів кешу.
public readonly record struct Coordinates
{
    public decimal Latitude
    {
        get;
    }
    public decimal Longitude
    {
        get;
    }

    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Latitude:F4},{Longitude:F4}");

    public Coordinates(decimal latitude, decimal longitude)
    {
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
            throw new LocationException(LocationError.InvalidRequest);
        // Координати канонізуються усіченням до чотирьох десяткових знаків.
        Latitude = decimal.Truncate(latitude * 10000m) / 10000m;
        Longitude = decimal.Truncate(longitude * 10000m) / 10000m;

        // Еквівалентні довготи й нульові координати отримують єдине представлення.
        if (Longitude == 180m)
            Longitude = -180m;
        if (Latitude == 0m)
            Latitude = 0m;
        if (Longitude == 0m)
            Longitude = 0m;
    }
}
