using System.Security.Claims;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Web.Authentication;
using MeteoAgregat.Web.OpenApi;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Web.Controllers;

[ApiController, Route("api/auth"), ServiceFilter(typeof(AccountRequestFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), RequestSizeLimit(16384)]
// HTTP-операції облікового запису узгоджують cookie-сеанс і захисний контекст клієнта.
public sealed class AuthController(
    IAccountService accounts,
    SqlTicketStore tickets,
    IAntiforgery antiforgery,
    IOptions<AccountOptions> options,
    IOptions<IdentityOptions> identity,
    TimeProvider clock
) : ControllerBase
{
    [ProducesResponseType(typeof(AuthCsrfResponse), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpGet("csrf"), AllowAnonymous]
    public IActionResult Csrf()
    {
        // Клієнт отримує CSRF-токен разом із чинними правилами пароля та умовами реєстрації.
        var t = antiforgery.GetAndStoreTokens(HttpContext);
        var password = identity.Value.Password;
        return Ok(
            new AuthCsrfResponse(
                t.RequestToken!,
                t.HeaderName!,
                options.Value.TermsVersion,
                new(
                    Math.Max(AccountValidation.MinPasswordLength, password.RequiredLength),
                    AccountValidation.MaxPasswordLength,
                    password.RequireUppercase,
                    password.RequireLowercase,
                    password.RequireDigit,
                    password.RequireNonAlphanumeric,
                    password.RequiredUniqueChars
                ),
                FavoriteRules.MaxCount
            )
        );
    }

    [ProducesResponseType(typeof(RegisterResponse), 201)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("register"), AllowAnonymous, EnableRateLimiting("auth-register")]
    // Реєстрація повертає ідентифікатор нового користувача без автоматичного входу.
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken token)
    {
        var id = await accounts.RegisterAsync(request, token);
        return StatusCode(201, new
        {
            userId = id
        });
    }

    [ProducesResponseType(typeof(LoginResponse), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth-login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken token)
    {
        // Новий вхід замінює попередню автентифікацію та оновлює CSRF-контекст.
        var principal = await accounts.LoginAsync(request, token);
        if (User.Identity?.IsAuthenticated == true)
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        var now = clock.GetUtcNow();
        await HttpContext.SignInAsync(
            IdentityConstants.ApplicationScheme,
            principal,
            new AuthenticationProperties
            {
                IssuedUtc = now,
                ExpiresUtc = now.Add(options.Value.AbsoluteLimit(request.RememberMe)),
                AllowRefresh = false,
                IsPersistent = request.RememberMe,
            }
        );
        HttpContext.User = principal;
        AccountSecurity.RotateCsrf(HttpContext);
        return Ok(new
        {
            authenticated = true
        });
    }

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("logout"), AllowAnonymous]
    // Вихід відкликає поточний серверний квиток і оновлює захисний контекст браузера.
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        HttpContext.User = new(new ClaimsIdentity());
        AccountSecurity.RotateCsrf(HttpContext);
        return NoContent();
    }

    [ProducesResponseType(typeof(AccountView), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpGet("me"), Authorize]
    public async Task<ActionResult<AccountView>> Me(CancellationToken token) =>
        Ok(await accounts.MeAsync(SqlTicketStore.UserId(User), token));

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("activity"), Authorize, EnableRateLimiting("auth-activity")]
    // Явна активність оновлює строк неактивності без зміни абсолютної межі сеансу.
    public async Task<IActionResult> Activity(CancellationToken token)
    {
        await tickets.ActivityAsync(User, token);
        return NoContent();
    }

    [ProducesResponseType(typeof(ForgotPasswordResponse), 202)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("forgot-password"), AllowAnonymous, EnableRateLimiting("auth-forgot")]
    public async Task<IActionResult> Forgot(ForgotPasswordRequest request, CancellationToken token)
    {
        // Однакова відповідь на запит відновлення не повідомляє про наявність облікового запису.
        await accounts.ForgotAsync(request, token);
        return Accepted(new
        {
            message = "Якщо обліковий запис існує, інструкцію буде надіслано на пошту."
        });
    }

    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    [HttpPost("reset-password"), AllowAnonymous, EnableRateLimiting("auth-reset")]
    // Після скидання пароля поточна cookie-автентифікація завершується.
    public async Task<IActionResult> Reset(ResetPasswordRequest request, CancellationToken token)
    {
        await accounts.ResetAsync(request, token);
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        AccountSecurity.RotateCsrf(HttpContext);
        return NoContent();
    }

    [HttpPost("change-password"), Authorize, EnableRateLimiting("auth-change-password")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 413, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 503, "application/problem+json")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken token)
    {
        // Після зміни пароля поточна автентифікація завершується й CSRF-токен оновлюється.
        await accounts.ChangePasswordAsync(User, request, token);
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        HttpContext.User = new(new ClaimsIdentity());
        AccountSecurity.RotateCsrf(HttpContext);
        return NoContent();
    }
}
