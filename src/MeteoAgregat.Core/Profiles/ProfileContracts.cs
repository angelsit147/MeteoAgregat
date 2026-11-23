using System.Text.Json.Serialization;

namespace MeteoAgregat.Core.Profiles;

public static class FavoriteRules
{
    public const int MaxCount = 5;
}

public sealed record ProfileLocation(
    Guid LocationId,
    string? Name,
    string? AdminRegion,
    string? Country,
    string? CountryCode,
    decimal Latitude,
    decimal Longitude,
    string? TimeZoneId,
    DateTimeOffset? CreatedAtUtc = null
);

public sealed record ProfileView(
    Guid UserId,
    string DisplayName,
    string Email,
    TemperatureUnit TemperatureUnit,
    ProfileLocation? DefaultLocation,
    string Version
);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateProfileRequest(string DisplayName, string Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateSettingsRequest(TemperatureUnit TemperatureUnit, Guid? DefaultLocationId, string Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DeleteAccountRequest(string CurrentPassword, bool Confirmed);

public interface IProfileService
{
    Task<ProfileView> GetAsync(Guid owner, CancellationToken token);
    Task<ProfileView> UpdateAsync(Guid owner, UpdateProfileRequest request, CancellationToken token);
    Task<ProfileView> SettingsAsync(Guid owner, UpdateSettingsRequest request, CancellationToken token);
    Task DeleteAsync(Guid owner, DeleteAccountRequest request, CancellationToken token);
}

public interface IFavoriteService
{
    Task<IReadOnlyList<ProfileLocation>> GetAsync(Guid owner, CancellationToken token);
    Task PutAsync(Guid owner, Guid locationId, CancellationToken token);
    Task RemoveAsync(Guid owner, Guid locationId, CancellationToken token);
}
