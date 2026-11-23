namespace MeteoAgregat.Core.Locations;

public static class IanaTimeZone
{
    public static string? Validate(string? id)
    {
        if (
            string.IsNullOrWhiteSpace(id)
            || id.Length > 100
            || id.Any(char.IsControl)
            || !TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _)
        )
            return null;
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(id);
            return id;
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }
}
