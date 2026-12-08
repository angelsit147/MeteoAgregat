using MeteoAgregat.Core.Locations;
using MeteoAgregat.Web.Authentication;
using MeteoAgregat.Web.Middleware;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MeteoAgregat.Web.Controllers;

[ApiController]
[Route("api/locations")]
[EnableRateLimiting("locations")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
// HTTP-операції відокремлюють пошук, попередній підпис координат і збереження локації.
public sealed class LocationsController(LocationService locations, IAntiforgery antiforgery) : ControllerBase
{
    [HttpPost("preview")]
    [RequestSizeLimit(4096)]
    [ServiceFilter(typeof(AccountRequestFilter))]
    // Попередній перегляд координат повертає підпис без створення підтвердженої локації.
    public async Task<ActionResult<LocationPreview?>> Preview(
        [FromBody] PreviewLocationRequest request,
        [FromServices] LocationPreviewService preview,
        CancellationToken cancellationToken
    )
    {
        return Ok(await preview.PreviewAsync(request, cancellationToken));
    }

    [HttpGet("search")]
    // Пошукові підказки перетворюються до публічного HTTP-контракту.
    public async Task<ActionResult<IReadOnlyList<LocationResponse>>> Search(
        [FromQuery] string? q,
        [FromQuery] int limit = 10,
        CancellationToken cancellationToken = default
    )
    {
        var results = await locations.SearchAsync(q, limit, cancellationToken);
        return Ok(results.Select(x => LocationResponse.From(x)).ToArray());
    }

    [HttpGet("csrf")]
    public ActionResult<CsrfResponse> Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfResponse(tokens.RequestToken!, tokens.HeaderName!));
    }

    [HttpPost("resolve")]
    [RequestSizeLimit(4096)]
    // Підтверджена локація зберігається лише після перевірки захисного токена запиту.
    public async Task<ActionResult<LocationResponse>> Resolve(
        [FromBody] ResolveLocationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            Response.StatusCode = 400;
            await ApiErrors.WriteAsync(
                HttpContext,
                new ProblemDetails
                {
                    Status = 400,
                    Title = "Оновіть захисний токен запиту.",
                    Extensions = { ["code"] = "csrf_invalid" },
                }
            );
            return new EmptyResult();
        }

        var resolved = await locations.ResolveAsync(request, cancellationToken);
        return Ok(LocationResponse.From(resolved.Location, resolved.LocationId));
    }
}

public sealed record CsrfResponse(string RequestToken, string HeaderName);

public sealed record LocationResponse(
    Guid? LocationId,
    string? Provider,
    string? ExternalId,
    string? Name,
    string? AdminRegion,
    string? Country,
    string? CountryCode,
    decimal Latitude,
    decimal Longitude,
    string? TimeZoneId
)
{
    public static LocationResponse From(LocationCandidate value, Guid? id = null) =>
        new(
            id,
            value.Provider,
            value.ExternalId,
            value.Name,
            value.AdminRegion,
            value.Country,
            value.CountryCode,
            value.Coordinates.Latitude,
            value.Coordinates.Longitude,
            value.TimeZoneId
        );
}
