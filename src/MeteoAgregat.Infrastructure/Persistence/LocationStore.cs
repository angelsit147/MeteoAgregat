using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.Infrastructure.Persistence;

// Сховище підтверджує й повторно використовує спільні записи локацій у SQL.
public sealed class LocationStore(MeteoDbContext database, TimeProvider clock)
    : ILocationStore,
        IConfirmedLocationReader
{
    public async Task<LocationRef?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var row = await database.Locations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
            return row is null ? null : ToRef(row);
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            throw new LocationException(LocationError.StorageUnavailable);
        }
    }

    public async Task<LocationRef> GetOrAddAsync(LocationCandidate location, CancellationToken cancellationToken)
    {
        try
        {
            var existing = await FindAsync(location, cancellationToken);
            if (existing is not null)
            {
                if (location.Provider is not null)
                {
                    existing.Name = location.Name;
                    existing.AdminRegion = location.AdminRegion;
                    existing.Country = location.Country;
                    existing.CountryCode = location.CountryCode;
                    existing.Latitude = location.Coordinates.Latitude;
                    existing.Longitude = location.Coordinates.Longitude;
                    existing.CoordinateKey = location.Coordinates.Key;
                    existing.TimeZoneId = location.TimeZoneId;
                    existing.TimeZoneSource = location.TimeZoneId is null ? null : location.Provider;
                    if (database.ChangeTracker.HasChanges())
                        await database.SaveChangesAsync(cancellationToken);
                }

                return ToRef(existing);
            }

            var entity = new Location
            {
                GeocodingProvider = location.Provider,
                ExternalId = location.ExternalId,
                CoordinateKey = location.Coordinates.Key,
                Latitude = location.Coordinates.Latitude,
                Longitude = location.Coordinates.Longitude,
                Name = location.Name,
                AdminRegion = location.AdminRegion,
                Country = location.Country,
                CountryCode = location.CountryCode,
                TimeZoneId = location.TimeZoneId,
                TimeZoneSource = location.TimeZoneId is null ? null : location.Provider,
                CreatedAtUtc = clock.GetUtcNow(),
            };
            database.Locations.Add(entity);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // Конфлікт одночасного додавання розв’язується читанням уже створеної локації.
                database.Entry(entity).State = EntityState.Detached;
                existing = await FindAsync(location, cancellationToken);
                if (existing is null)
                    throw;
                return ToRef(existing);
            }

            return ToRef(entity);
        }
        catch (Exception exception) when (exception is SqlException or DbUpdateException or InvalidOperationException)
        {
            throw new LocationException(LocationError.StorageUnavailable);
        }
    }

    // Ідентичність локації визначається зовнішнім посиланням або канонічними координатами.
    private Task<Location?> FindAsync(LocationCandidate location, CancellationToken cancellationToken) =>
        location.Provider is not null
            ? database.Locations.SingleOrDefaultAsync(
                x => x.GeocodingProvider == location.Provider && x.ExternalId == location.ExternalId,
                cancellationToken
            )
            : database.Locations.SingleOrDefaultAsync(
                x => x.GeocodingProvider == null && x.ExternalId == null && x.CoordinateKey == location.Coordinates.Key,
                cancellationToken
            );

    private static LocationRef ToRef(Location value) =>
        new(
            value.Id,
            new(
                value.GeocodingProvider,
                value.ExternalId,
                value.Name,
                value.AdminRegion,
                value.Country,
                value.CountryCode,
                new(value.Latitude, value.Longitude),
                value.TimeZoneId
            )
        );
}
