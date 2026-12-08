using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Web.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MeteoAgregat.Web.Controllers;

[ApiController, Route("api/profile"), Authorize, ServiceFilter(typeof(AccountRequestFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), RequestSizeLimit(8192)]
// Профіль і налаштування змінюються від імені автентифікованого власника.
public sealed class ProfileController(IProfileService profiles) : ControllerBase
{
    [ProducesResponseType(typeof(ProfileView), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpGet]
    public async Task<ActionResult<ProfileView>> Get(CancellationToken token) =>
        Ok(await profiles.GetAsync(SqlTicketStore.UserId(User), token));

    [ProducesResponseType(typeof(ProfileView), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPut]
    public async Task<ActionResult<ProfileView>> Put(UpdateProfileRequest request, CancellationToken token) =>
        Ok(await profiles.UpdateAsync(SqlTicketStore.UserId(User), request, token));

    [ProducesResponseType(typeof(ProfileView), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPut("settings")]
    public async Task<ActionResult<ProfileView>> Settings(UpdateSettingsRequest request, CancellationToken token) =>
        Ok(await profiles.SettingsAsync(SqlTicketStore.UserId(User), request, token));

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpDelete, EnableRateLimiting("auth-delete")]
    public async Task<IActionResult> Delete(DeleteAccountRequest request, CancellationToken token)
    {
        await profiles.DeleteAsync(SqlTicketStore.UserId(User), request, token);
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        AccountSecurity.RotateCsrf(HttpContext);
        return NoContent();
    }
}

[ApiController, Route("api/favorites"), Authorize, ServiceFilter(typeof(AccountRequestFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), RequestSizeLimit(1024)]
// Власник обраних локацій визначається серверною автентифікацією.
public sealed class FavoritesController(IFavoriteService favorites) : ControllerBase
{
    [ProducesResponseType(typeof(IReadOnlyList<ProfileLocation>), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProfileLocation>>> Get(CancellationToken token)
    {
        var owner = SqlTicketStore.UserId(User);
        var result = await favorites.GetAsync(owner, token);
        Response.Headers["X-Meteo-UserId"] = owner.ToString();
        return Ok(result);
    }

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPut("{locationId:guid}")]
    public async Task<IActionResult> Put(Guid locationId, CancellationToken token)
    {
        var owner = SqlTicketStore.UserId(User);
        await favorites.PutAsync(owner, locationId, token);
        Response.Headers["X-Meteo-UserId"] = owner.ToString();
        return NoContent();
    }

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpDelete("{locationId:guid}")]
    public async Task<IActionResult> Delete(Guid locationId, CancellationToken token)
    {
        var owner = SqlTicketStore.UserId(User);
        await favorites.RemoveAsync(owner, locationId, token);
        Response.Headers["X-Meteo-UserId"] = owner.ToString();
        return NoContent();
    }
}
