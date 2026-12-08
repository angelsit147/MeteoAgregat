using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MeteoAgregat.Web.Middleware;

internal static class ApiErrors
{
    // Відповідь про помилку доповнюється кодом і traceId зі штатним резервним JSON-записом.
    public static async Task WriteAsync(HttpContext context, ProblemDetails problem)
    {
        problem.Extensions.TryAdd("traceId", Activity.Current?.Id ?? context.TraceIdentifier);
        problem.Extensions.TryAdd("code", Code(problem.Status ?? 500));
        var written = await context
            .RequestServices.GetRequiredService<IProblemDetailsService>()
            .TryWriteAsync(new()
            {
                HttpContext = context,
                ProblemDetails = problem
            });
        if (!written)
        {
            await context.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: context.RequestAborted
            );
        }
    }

    public static string Code(int status) =>
        status switch
        {
            400 => "validation_failed",
            404 => "not_found",
            405 => "method_not_allowed",
            413 => "payload_too_large",
            415 => "unsupported_media_type",
            _ => "http_error",
        };

    public static string Title(int status) =>
        status switch
        {
            400 => "Некоректний запит.",
            404 => "Ресурс не знайдено.",
            405 => "Метод не підтримується.",
            413 => "Тіло запиту завелике.",
            415 => "Формат даних не підтримується.",
            _ => "Не вдалося виконати запит.",
        };
}
