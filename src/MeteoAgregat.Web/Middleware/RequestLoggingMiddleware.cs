using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace MeteoAgregat.Web.Middleware;

public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            // Журнал містить назву кінцевої точки замість повної адреси з параметрами запиту.
            var aborted = context.RequestAborted.IsCancellationRequested;
            var level = aborted ? LogLevel.Debug : LogLevel.Information;
            if (logger.IsEnabled(level))
                logger.Log(
                    level,
                    "HTTP {Method} {Endpoint} returned {StatusCode} in {ElapsedMs} ms; TraceId {TraceId}",
                    context.Request.Method,
                    (context.GetEndpoint() ?? context.Features.Get<IExceptionHandlerFeature>()?.Endpoint)?.DisplayName
                        ?? "unmatched",
                    aborted ? 499 : context.Response.StatusCode,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Activity.Current?.Id ?? context.TraceIdentifier
                );
        }
    }
}
