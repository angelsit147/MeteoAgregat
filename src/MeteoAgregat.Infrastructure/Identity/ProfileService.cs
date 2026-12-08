using System.Data;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.Infrastructure.Identity;

// Сервіс профілю узгоджує персональні дані, версію налаштувань і видалення користувача.
public sealed class ProfileService(MeteoDbContext db, UserManager<ApplicationUser> users) : IProfileService
{
    public Task<ProfileView> GetAsync(Guid owner, CancellationToken token) =>
        AccountDatabase.Guard(() => Read(owner, token));

    // Профіль повертає збережені налаштування разом із версією для наступного оновлення.
    private async Task<ProfileView> Read(Guid owner, CancellationToken token)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner, token)
            ?? throw new AccountException(AccountError.Unauthorized);
        var settings = await db.UserSettings.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == owner, token)
            ?? throw new AccountException(AccountError.StorageUnavailable);
        var location = settings.DefaultLocationId is { } id
            ? await db.Locations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
            : null;
        return new(
            user.Id,
            user.DisplayName,
            user.Email!,
            settings.TemperatureUnit,
            location is null ? null : Card(location),
            Convert.ToBase64String(settings.RowVersion)
        );
    }

    // Оновлення імені перевіряє актуальність форми в транзакції власника.
    public Task<ProfileView> UpdateAsync(Guid owner, UpdateProfileRequest request, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            var name = AccountValidation.Name(request.DisplayName);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockUser(db, owner, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            var settings = await Version(owner, request.Version, token);
            user.DisplayName = name;
            // Зміна імені також оновлює спільну версію профілю та налаштувань.
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            db.Entry(settings).Property(x => x.TemperatureUnit).IsModified = true;
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return await Read(owner, token);
        });

    // Одиниця температури та типова локація зберігаються з перевіркою версії профілю.
    public Task<ProfileView> SettingsAsync(Guid owner, UpdateSettingsRequest request, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            if (!Enum.IsDefined(request.TemperatureUnit))
                throw new AccountException(AccountError.Validation);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            _ = await AccountDatabase.LockUser(db, owner, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            var settings = await Version(owner, request.Version, token);
            if (request.DefaultLocationId is { } id && !await db.Locations.AnyAsync(x => x.Id == id, token))
                throw new AccountException(AccountError.NotFound);
            settings.TemperatureUnit = request.TemperatureUnit;
            settings.DefaultLocationId = request.DefaultLocationId;
            db.Entry(settings).Property(x => x.TemperatureUnit).IsModified = true;
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return await Read(owner, token);
        });

    private async Task<UserSettings> Version(Guid owner, string version, CancellationToken token)
    {
        byte[] expected;
        try
        {
            expected = Convert.FromBase64String(version);
        }
        catch (Exception e) when (e is FormatException or ArgumentNullException)
        {
            throw new AccountException(AccountError.Validation);
        }

        if (expected.Length != 8)
            throw new AccountException(AccountError.Validation);
        var row = await db.UserSettings.SingleOrDefaultAsync(x => x.UserId == owner, token)
            ?? throw new AccountException(AccountError.StorageUnavailable);
        // Версія рядка запобігає перезапису налаштувань застарілою формою.
        if (!row.RowVersion.SequenceEqual(expected))
            throw new AccountException(AccountError.Conflict);
        db.Entry(row).Property(x => x.RowVersion).OriginalValue = expected;
        return row;
    }

    // Видалення облікового запису транзакційно прибирає пов’язані персональні записи.
    public async Task DeleteAsync(Guid owner, DeleteAccountRequest request, CancellationToken token)
    {
        if (!request.Confirmed || request.CurrentPassword is null || request.CurrentPassword.Length is < 1 or > 128)
            throw new AccountException(AccountError.Validation);
        await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockUser(db, owner, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            // Видалення підтверджується чинним паролем власника облікового запису.
            if (!await users.CheckPasswordAsync(user, request.CurrentPassword))
                throw new AccountException(AccountError.InvalidCredentials);

            if (!(await users.DeleteAsync(user)).Succeeded)
                throw new AccountException(AccountError.Conflict);
            await tx.CommitAsync(token);
            return true;
        });
    }

    internal static ProfileLocation Card(Location location, DateTimeOffset? created = null) =>
        new(
            location.Id,
            location.Name,
            location.AdminRegion,
            location.Country,
            location.CountryCode,
            location.Latitude,
            location.Longitude,
            location.TimeZoneId,
            created
        );
}

// Список обраного прив’язується до власника зі спільним обмеженням кількості локацій.
public sealed class FavoriteService(MeteoDbContext db, TimeProvider clock) : IFavoriteService
{
    public Task<IReadOnlyList<ProfileLocation>> GetAsync(Guid owner, CancellationToken token) =>
        AccountDatabase.Guard<IReadOnlyList<ProfileLocation>>(async () =>
        {
            if (!await db.Users.AnyAsync(x => x.Id == owner, token))
                throw new AccountException(AccountError.Unauthorized);
            return await (
                from favorite in db.FavoriteLocations.AsNoTracking()
                join location in db.Locations.AsNoTracking() on favorite.LocationId equals location.Id
                where favorite.UserId == owner
                orderby favorite.CreatedAtUtc, favorite.LocationId
                select new ProfileLocation(
                    location.Id,
                    location.Name,
                    location.AdminRegion,
                    location.Country,
                    location.CountryCode,
                    location.Latitude,
                    location.Longitude,
                    location.TimeZoneId,
                    favorite.CreatedAtUtc
                )
            ).ToArrayAsync(token);
        });

    // Блокування власника узгоджує перевірку ліміту з одночасним додаванням обраного.
    public async Task PutAsync(Guid owner, Guid locationId, CancellationToken token) =>
        await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            _ = await AccountDatabase.LockUser(db, owner, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            if (!await db.Locations.AnyAsync(x => x.Id == locationId, token))
                throw new AccountException(AccountError.NotFound);
            // Повторне додавання наявної локації не витрачає місце у списку обраного.
            if (!await db.FavoriteLocations.AnyAsync(x => x.UserId == owner && x.LocationId == locationId, token))
            {
                if (await db.FavoriteLocations.CountAsync(x => x.UserId == owner, token) >= FavoriteRules.MaxCount)
                    throw new AccountException(AccountError.FavoriteLimitReached);
                db.FavoriteLocations.Add(
                    new()
                    {
                        UserId = owner,
                        LocationId = locationId,
                        CreatedAtUtc = clock.GetUtcNow(),
                    }
                );
            }

            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return true;
        });

    public async Task RemoveAsync(Guid owner, Guid locationId, CancellationToken token) =>
        await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            _ = await AccountDatabase.LockUser(db, owner, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            await db
                .FavoriteLocations.Where(x => x.UserId == owner && x.LocationId == locationId)
                .ExecuteDeleteAsync(token);
            await tx.CommitAsync(token);
            return true;
        });
}
