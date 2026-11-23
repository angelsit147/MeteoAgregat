using MeteoAgregat.Core.Profiles;

namespace MeteoAgregat.Infrastructure.Persistence.Entities;

public sealed class UserSettings
{
    public Guid UserId
    {
        get; set;
    }
    public TemperatureUnit TemperatureUnit
    {
        get; set;
    }
    public Guid? DefaultLocationId
    {
        get; set;
    }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FavoriteLocation
{
    public Guid UserId
    {
        get; set;
    }
    public Guid LocationId
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
