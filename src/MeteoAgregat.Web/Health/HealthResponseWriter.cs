using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MeteoAgregat.Web.Health;

// HTTP-відповідь перевірки працездатності містить підсумкові статуси та не кешується.
internal static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(
            new
            {
                status = report.Status.ToString(),
                checks = report.Entries.ToDictionary(entry => entry.Key, entry => entry.Value.Status.ToString()),
            },
            context.RequestAborted
        );
    }
}
