using System.Globalization;
using System.Text;

namespace MeteoAgregat.Core.Locations;

// Сервіс узгоджує пошук і підтвердження локації перед наданням її прогнозу.
public sealed class LocationService(IGeocodingProvider geocoder, ILocationStore store)
{
    public const string Provider = "open-meteo";

    // Пошук допускається лише для придатної довжини запиту та обмеженої кількості підказок.
    public Task<IReadOnlyList<LocationCandidate>> SearchAsync(
        string? query,
        int limit,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (limit is < 1 or > 10 || query?.Length > 1024 || query?.Any(char.IsControl) == true)
            throw new LocationException(LocationError.InvalidRequest);
        string normalized;
        try
        {
            // Пошуковий запит нормалізується до NFC без підміни назви населеного пункту.
            normalized = (query ?? string.Empty).Trim().Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            throw new LocationException(LocationError.InvalidRequest);
        }

        if (normalized.Length > 100)
            throw new LocationException(LocationError.InvalidRequest);
        return normalized.Length < 2
            ? Task.FromResult<IReadOnlyList<LocationCandidate>>([])
            : geocoder.SearchAsync(normalized, limit, cancellationToken);
    }

    // Підтвердження перетворює зовнішню підказку або координати на збережену локацію.
    public async Task<LocationRef> ResolveAsync(ResolveLocationRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Локація задається одним способом: посиланням на джерело або парою координат.
        var hasReference = request.Provider is not null || request.ExternalId is not null;
        var hasCoordinates = request.Lat.HasValue || request.Lon.HasValue;
        if (hasReference == hasCoordinates)
            throw new LocationException(LocationError.InvalidRequest);
        LocationCandidate location;
        if (hasReference)
        {
            if (
                request.Provider != Provider
                || request.ExternalId is null
                || request.ExternalId.Length > 12
                || !int.TryParse(request.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id <= 0
            )
                throw new LocationException(LocationError.InvalidRequest);
            // Перед збереженням дані вибраної підказки повторно отримуються за її ідентифікатором.
            location = await geocoder.GetAsync(id.ToString(CultureInfo.InvariantCulture), cancellationToken)
                ?? throw new LocationException(LocationError.NotFound);
        }
        else
        {
            if (!request.Lat.HasValue || !request.Lon.HasValue)
                throw new LocationException(LocationError.InvalidRequest);
            location = new(null, null, null, null, null, null, new(request.Lat.Value, request.Lon.Value), null);
        }

        return await store.GetOrAddAsync(location, cancellationToken);
    }
}
