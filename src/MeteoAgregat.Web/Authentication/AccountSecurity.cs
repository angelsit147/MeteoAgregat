using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Web.Middleware;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Web.Authentication;

// Захист ключів, cookie й серверних сеансів налаштовується в єдиній точці композиції.
public static class AccountSecurity
{
    internal static readonly string[] RateLimitPolicyNames =
    [
        "register",
        "login",
        "forgot",
        "reset",
        "activity",
        "delete",
        "change-password",
    ];

    public const string CookieName = "__Host-MeteoAgregat.Auth";

    public static void Configure(WebApplicationBuilder builder)
    {
        var path = builder.Configuration["DataProtection:KeyDirectory"];
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MeteoAgregat",
                "DataProtection"
            );
        path = Path.GetFullPath(path);
        if (
            path.StartsWith(
                Path.Combine(builder.Environment.ContentRootPath, "wwwroot"),
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new InvalidOperationException("Data Protection keys must not be public.");
        // Сховище ключів не допускається всередині дерева вихідного коду.
        for (
            var current = new DirectoryInfo(builder.Environment.ContentRootPath);
            current is not null;
            current = current.Parent
        )
            if (
                File.Exists(Path.Combine(current.FullName, "MeteoAgregat.sln"))
                || Directory.Exists(Path.Combine(current.FullName, ".git"))
            )
            {
                if (
                    path.Equals(current.FullName, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(
                        current.FullName + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    throw new InvalidOperationException("Data Protection keys must be outside the source workspace.");
                break;
            }

        var directory = Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            var sid = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("Windows user unavailable.");
            // Доступ до каталогу ключів обмежується поточним обліковим записом і SYSTEM.
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.SetOwner(sid);
            foreach (var owner in new[] { sid, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
                acl.AddAccessRule(
                    new FileSystemAccessRule(
                        owner,
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow
                    )
                );
            directory.SetAccessControl(acl);
        }
        else
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var protection = builder
            .Services.AddDataProtection()
            .SetApplicationName("MeteoAgregat")
            .PersistKeysToFileSystem(directory);
        // Ключі захищаються заданим сертифікатом або DPAPI поточного користувача Windows.
        var thumbprint = builder.Configuration["DataProtection:CertificateThumbprint"];
        if (!string.IsNullOrWhiteSpace(thumbprint))
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly);
            var certificate = store
                .Certificates.Find(X509FindType.FindByThumbprint, thumbprint, true)
                .OfType<X509Certificate2>()
                .SingleOrDefault(x => x.HasPrivateKey)
                ?? throw new InvalidOperationException("Data Protection certificate unavailable.");
            protection.ProtectKeysWithCertificate(certificate);
        }
        else if (OperatingSystem.IsWindows())
        {
            protection.ProtectKeysWithDpapi(protectToLocalMachine: false);
        }
        else
            throw new InvalidOperationException(
                "Configure a protected Data Protection certificate and restricted persistent directory."
            );
        builder
            .Services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.ApplicationScheme)
            .AddScheme<AuthenticationSchemeOptions, PublicReadAuthenticationHandler>("PublicRead", _ => { });
        builder
            .Services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<SqlTicketStore, TimeProvider, IOptions<AccountOptions>>(
                (o, tickets, clock, settings) =>
                {
                    o.Cookie.Name = CookieName;
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    o.Cookie.SameSite = SameSiteMode.Lax;
                    o.Cookie.Path = "/";
                    o.SlidingExpiration = false;
                    o.ExpireTimeSpan = TimeSpan.FromHours(settings.Value.AbsoluteHours);
                    o.TimeProvider = clock;
                    o.SessionStore = tickets;

                    o.ForwardDefaultSelector = context => IsPublicRead(context.Request) ? "PublicRead" : null;
                    o.Events = new CookieAuthenticationEvents
                    {
                        OnRedirectToLogin = c => Error(c.HttpContext, 401, "authentication_required"),
                        OnRedirectToAccessDenied = c => Error(c.HttpContext, 403, "access_denied"),
                    };
                }
            );
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<AccountRequestFilter>();
        builder.Logging.AddFilter("Microsoft.AspNetCore.Identity", LogLevel.None);

        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Update", LogLevel.None);
    }

    private static bool IsPublicRead(HttpRequest request) =>
        HttpMethods.IsGet(request.Method)
        && (
            request.Path.StartsWithSegments("/health")
            || request.Path.Equals("/api/forecasts", StringComparison.OrdinalIgnoreCase)
            || request.Path.Equals("/api/locations/search", StringComparison.OrdinalIgnoreCase)
        );

    private static Task Error(HttpContext context, int status, string code)
    {
        context.Response.StatusCode = status;
        context.Response.Headers.CacheControl = "no-store";
        return ApiErrors.WriteAsync(
            context,
            new ProblemDetails
            {
                Status = status,
                Title = status == 401 ? "Потрібно увійти до облікового запису." : "Доступ заборонено.",
                Extensions = { ["code"] = code },
            }
        );
    }

    public static void RotateCsrf(HttpContext context) =>
        context.Response.Cookies.Delete(
            "MeteoAgregat.Csrf",
            new CookieOptions
            {
                Path = "/",
                Secure = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
            }
        );
}

// Публічні читання можуть виконуватися без відновлення приватного SQL-сеансу.
public sealed class PublicReadAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
        Task.FromResult(AuthenticateResult.NoResult());
}

// Змінювальні облікові запити проходять узгоджену перевірку походження та CSRF-токена.
public sealed class AccountRequestFilter(IAntiforgery antiforgery) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsGet(context.HttpContext.Request.Method))
        {
            await next();
            return;
        }

        var request = context.HttpContext.Request;
        // Походження змінювального запиту звіряється з фактичним походженням сервера.
        var origin = request.Headers.Origin.ToString();
        if (
            request.Headers["Sec-Fetch-Site"] == "cross-site"
            || origin.Length != 0
                && (
                    !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    || uri.UserInfo.Length != 0
                    || uri.Query.Length != 0
                    || uri.Fragment.Length != 0
                    || uri.AbsolutePath != "/"
                    || !string.Equals(
                        uri.GetLeftPart(UriPartial.Authority),
                        request.Scheme + "://" + request.Host,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
        )
        {
            context.Result = Problem(403, "origin_forbidden", "Стороннє походження запиту заборонено.");
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = Problem(400, "csrf_invalid", "Оновіть захисний токен запиту.");
            return;
        }

        await next();
    }

    private static ObjectResult Problem(int status, string code, string title) =>
        new(
            new ProblemDetails
            {
                Status = status,
                Title = title,
                Extensions =
                {
                    ["code"] = code,
                    ["traceId"] = System.Diagnostics.Activity.Current?.Id ?? "unavailable",
                },
            }
        )
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" },
        };
}
