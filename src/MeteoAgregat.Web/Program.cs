using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MeteoAgregat.Infrastructure;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Web.Authentication;
using MeteoAgregat.Web.Configuration;
using MeteoAgregat.Web.Health;
using MeteoAgregat.Web.Middleware;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

// Точка запуску поєднує інфраструктуру, захист, HTTP-конвеєр і статичний клієнт.
var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();

builder.Logging.AddJsonConsole();

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddSingleton(TimeProvider.System);

AccountSecurity.Configure(builder);

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "MeteoAgregat.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

builder
    .Services.AddOptions<LocationEndpointOptions>()
    .BindConfiguration("LocationEndpoints")
    .Validate(o => o.RequestsPerMinute is >= 1 and <= 300, "Некоректний ліміт запитів локацій.")
    .ValidateOnStart();

builder
    .Services.AddOptions<ForecastEndpointOptions>()
    .BindConfiguration("ForecastEndpoints")
    .Validate(o => o.RequestsPerMinute is >= 1 and <= 120, "Некоректний ліміт запитів прогнозу.")
    .ValidateOnStart();

builder.Services.AddRateLimiter(options =>
{
    foreach (var name in AccountSecurity.RateLimitPolicyNames)
    {
        options.AddPolicy("auth-" + name, context =>
            RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ =>
            {
                var o = context.RequestServices.GetRequiredService<IOptions<AccountOptions>>().Value;
                var limit = name switch
                {
                    "register" => o.RegisterPerMinute,
                    "login" => o.LoginPerMinute,
                    "forgot" => o.ForgotPerMinute,
                    "reset" => o.ResetPerMinute,
                    "activity" => o.ActivityPerMinute,
                    "change-password" => o.ChangePasswordPerMinute,
                    _ => o.DeletePerMinute,
                };
                return new()
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                };
            })
        );
    }

    options.AddPolicy("forecasts", context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ =>
            new()
            {
                PermitLimit = context
                    .RequestServices.GetRequiredService<IOptions<ForecastEndpointOptions>>()
                    .Value.RequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }
        )
    );
    options.AddPolicy("locations", context =>
        RateLimitPartition.GetFixedWindowLimiter("locations", _ =>
            new()
            {
                PermitLimit = context
                    .RequestServices.GetRequiredService<IOptions<LocationEndpointOptions>>()
                    .Value.RequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }
        )
    );
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = 429;
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
        await ApiErrors.WriteAsync(
            context.HttpContext,
            new ProblemDetails
            {
                Status = 429,
                Title = "Забагато запитів. Спробуйте пізніше.",
                Extensions = { ["code"] = "rate_limited" },
            }
        );
    };
});

builder
    .Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false))
    );

builder.Services.Configure<ApiBehaviorOptions>(options =>
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Перевірте введені дані.",
            Type = "https://httpstatuses.io/400",
        };
        problem.Extensions["code"] = "validation_failed";
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }
);

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions.TryAdd(
            "traceId",
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier
        );
        context.ProblemDetails.Extensions.TryAdd("code", ApiErrors.Code(context.ProblemDetails.Status ?? 500));
    }
);

builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>("database", tags: ["ready"]);

builder.Services.AddOpenApi(MeteoAgregat.Web.OpenApi.ApiContractDocumentation.Configure);

var app = builder.Build();

if (builder.Configuration.GetValue<bool>("WeatherSmoke:Run"))
{
    if (!app.Environment.IsDevelopment())
    {
        await Console.Error.WriteLineAsync("WeatherSmoke дозволено тільки в Development.");
        Environment.ExitCode = 2;
    }
    else
        Environment.ExitCode = await MeteoAgregat.Web.Diagnostics.WeatherSmoke.RunAsync(
            app.Services,
            builder.Configuration
        );
    await app.DisposeAsync();
    return;
}

app.UseMiddleware<RequestLoggingMiddleware>();

app.UseExceptionHandler(new ExceptionHandlerOptions { SuppressDiagnosticsCallback = _ => true });

app.UseStatusCodePages(async context =>
{
    var response = context.HttpContext.Response;
    await ApiErrors.WriteAsync(
        context.HttpContext,
        new ProblemDetails
        {
            Status = response.StatusCode,
            Title = ApiErrors.Title(response.StatusCode),
            Type = $"https://httpstatuses.io/{response.StatusCode}",
        }
    );
});

if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseHttpsRedirection();

app.UseRouting();

app.Use(
    async (context, next) =>
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        context.Response.Headers["Permissions-Policy"] = "geolocation=(self)";
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'; object-src 'none'";
        if (
            context.Request.Path == "/"
            || context.Request.Path.Value?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) == true
        )
            context.Response.Headers.CacheControl = "no-store";
        // Сторінка відновлення не передає параметри посилання через Referer і не кешується.
        if (context.Request.Path == "/reset-password.html")
        {
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers.CacheControl = "no-store";
        }

        if (
            context.Request.Path.StartsWithSegments("/api/auth")
            || context.Request.Path.StartsWithSegments("/api/profile")
            || context.Request.Path.StartsWithSegments("/api/favorites")
        )
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            });
        await next();
    }
);

app.UseDefaultFiles();

app.MapMethods("/terms.html", ["GET", "HEAD"], () =>
    Results.File(Path.Combine(app.Environment.WebRootPath, "assets", "react", "terms.html"), "text/html; charset=utf-8")
);

app.MapMethods("/privacy.html", ["GET", "HEAD"], () =>
    Results.File(
        Path.Combine(app.Environment.WebRootPath, "assets", "react", "privacy.html"),
        "text/html; charset=utf-8"
    )
);

app.UseStaticFiles(
    new StaticFileOptions { OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-store" }
);

app.UseCookiePolicy(
    new CookiePolicyOptions
    {
        HttpOnly = Microsoft.AspNetCore.CookiePolicy.HttpOnlyPolicy.Always,
        Secure = CookieSecurePolicy.Always,
        MinimumSameSitePolicy = SameSiteMode.Unspecified,
    }
);

app.UseAuthentication();

app.UseRateLimiter();

app.UseAuthorization();

app.MapControllers();

// Перевірка життєздатності процесу відокремлена від готовності бази даних.
app.MapHealthChecks(
    "/health/live",
    new HealthCheckOptions { Predicate = _ => false, ResponseWriter = HealthResponseWriter.WriteAsync }
);

app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions
    {
        Predicate = check => check.Tags.Contains("ready"),
        ResponseWriter = HealthResponseWriter.WriteAsync,
    }
);

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

await app.RunAsync();
