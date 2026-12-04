using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Playwright;

namespace MeteoAgregat.IntegrationTests;

internal static class CausalTrace
{
    internal const string Header = "X-Meteo-Test-Case";
    internal static readonly AsyncLocal<string?> Current = new();
    private static readonly object Sync = new();
    private static int rows;

    private sealed record CaseTag(string Id);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPage, CaseTag> Pages = new();
    internal static bool Enabled => Environment.GetEnvironmentVariable("METEO_CAUSAL_TRACE") == "1";

    internal static string? Route(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        return uri.AbsolutePath is "/api/locations/search" or "/api/locations/resolve" or "/api/forecasts"
            ? uri.AbsolutePath
            : null;
    }

    internal static void Write(string stage, object data)
    {
        if (!Enabled)
            return;
        var directory = Environment.GetEnvironmentVariable("METEO_CAUSAL_DIRECTORY");
        if (string.IsNullOrEmpty(directory))
            return;
        lock (Sync)
        {
            if (rows++ >= 100000)
                return;
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, $"events-{Environment.ProcessId}.jsonl"),
                JsonSerializer.Serialize(
                    new
                    {
                        utc = DateTimeOffset.UtcNow,
                        stage,
                        data,
                    }
                ) + "\n"
            );
        }
    }

    internal static void Page(IPage page, string id)
    {
        Pages.Add(page, new(id));
        page.Request += (_, r) =>
        {
            if (Route(r.Url) is { } route)
                Write("browser.request", new
                {
                    id,
                    route
                });
        };
        page.Response += (_, r) =>
        {
            if (Route(r.Url) is { } route)
                Write(
                    "browser.response",
                    new
                    {
                        id,
                        route,
                        r.Status,
                    }
                );
        };
        page.RequestFailed += (_, r) =>
        {
            if (Route(r.Url) is { } route)
                Write("browser.requestfailed", new
                {
                    id,
                    route
                });
        };
        page.PageError += (_, _) => Write("browser.javascript-error", new { id });
    }

    internal static async Task Action(IPage page, string stage)
    {
        if (!Enabled)
            return;
        var id = Pages.TryGetValue(page, out var tag) ? tag.Id : null;
        Write(
            stage,
            new
            {
                id,
                state = await page.EvaluateAsync<object>(
                    """
                    () => ({ titlePresent: !!document.querySelector('#locationTitle'),
                        titleIsKyiv: document.querySelector('#locationTitle')?.textContent === 'Київ',
                        options: document.querySelectorAll('[role=option]').length,
                        busy: document.querySelector('[role=combobox]')?.getAttribute('aria-busy'),
                        alertCount: document.querySelectorAll('[role=alert]').length })
                    """
                ),
            }
        );
    }
}

internal sealed class CausalStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Use(
                async (context, continuation) =>
                {
                    var route = context.Request.Path.Value;
                    var raw = context.Request.Headers[CausalTrace.Header].ToString();
                    if (
                        !CausalTrace.Enabled
                        || !Guid.TryParseExact(raw, "N", out _)
                        || route is not ("/api/locations/search" or "/api/locations/resolve" or "/api/forecasts")
                    )
                    {
                        await continuation();
                        return;
                    }
                    var request = Guid.NewGuid().ToString("N");
                    context.Items[CausalTrace.Header] = request;
                    var timer = Stopwatch.StartNew();
                    CausalTrace.Write(
                        "server.begin",
                        new
                        {
                            id = raw,
                            request,
                            route,
                        }
                    );
                    try
                    {
                        await continuation();
                    }
                    finally
                    {
                        CausalTrace.Write(
                            "server.end",
                            new
                            {
                                id = raw,
                                request,
                                route,
                                status = context.Response.StatusCode,
                                aborted = context.RequestAborted.IsCancellationRequested,
                                elapsedMs = timer.ElapsedMilliseconds,
                            }
                        );
                    }
                }
            );
            next(app);
        };
}

internal sealed class CausalSqlInterceptor(IHttpContextAccessor accessor) : DbCommandInterceptor
{
    private void Record(string phase, DbCommand command, CommandEventData data)
    {
        if (
            !CausalTrace.Enabled
            || command.Connection is not SqlConnection connection
            || !connection.Database.StartsWith("MeteoAgregatTests_", StringComparison.Ordinal)
        )
            return;
        var http = accessor.HttpContext;
        var id = http?.Request.Headers[CausalTrace.Header].ToString() ?? CausalTrace.Current.Value;
        if (id is null || !Guid.TryParseExact(id, "N", out _))
            return;
        CausalTrace.Write(
            phase,
            new
            {
                id,
                request = http?.Items[CausalTrace.Header],
                command = data.CommandId,
                connection = connection.ClientConnectionId,
                serverSession = connection.State == System.Data.ConnectionState.Open
                    ? connection.ServerProcessId
                    : (int?)null,
                database = connection.Database,
                kind = data.ExecuteMethod.ToString(),
            }
        );
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand c,
        CommandEventData d,
        InterceptionResult<DbDataReader> r,
        CancellationToken t = default
    )
    {
        Record("sql.begin", c, d);
        return ValueTask.FromResult(r);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand c,
        CommandExecutedEventData d,
        DbDataReader r,
        CancellationToken t = default
    )
    {
        Record("sql.end", c, d);
        return ValueTask.FromResult(r);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand c,
        CommandEventData d,
        InterceptionResult<int> r,
        CancellationToken t = default
    )
    {
        Record("sql.begin", c, d);
        return ValueTask.FromResult(r);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand c,
        CommandExecutedEventData d,
        int r,
        CancellationToken t = default
    )
    {
        Record("sql.end", c, d);
        return ValueTask.FromResult(r);
    }

    public override Task CommandFailedAsync(DbCommand c, CommandErrorEventData d, CancellationToken t = default)
    {
        Record("sql.failed", c, d);
        return Task.CompletedTask;
    }
}
