using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.Playwright;

namespace MeteoAgregat.IntegrationTests.Browser;

public static class BrowserCoverage
{
    private static readonly ConcurrentDictionary<IBrowserContext, byte> Contexts = new();
    private static string? Output => Environment.GetEnvironmentVariable("METEO_CLIENT_COVERAGE_DIR");

    private const string Snapshot = """
        () => globalThis.__meteoCoverageSnapshot?.() ?? null
        """;

    private const string Initialize = """
        (() => {
          const documentId = crypto.randomUUID();
          globalThis.__meteoCoverageSnapshot = () => ({
            documentId,
            coverage: Object.fromEntries(Object.entries(globalThis.__coverage__ ?? {}).map(([file, data]) => [
              file, { hash: data.hash, s: data.s, f: data.f, b: data.b }
            ]))
          });
          const emit = () => {
            void globalThis.__meteoCoverageEmit(globalThis.__meteoCoverageSnapshot());
          };
          const lifecycle = [
            [window, 'pagehide'], [window, 'pageshow'], [document, 'visibilitychange']
          ];
          for (const [target, name] of lifecycle) target.addEventListener(name, emit);
          addEventListener('load', () => {
            for (const [target, name] of lifecycle) {
              target.removeEventListener(name, emit);
              target.addEventListener(name, emit);
            }
          }, { once: true });
        })();
        """;

    public static IBrowser Wrap(IBrowser browser) => Output is null
        ? browser
        : CoverageProxy.Create(browser, CaptureAll);

    public static async Task<IBrowserContext> WrapContext(IBrowserContext context)
    {
        var output = Output;
        if (output is null)
            return context;
        if (!Contexts.TryAdd(context, 0))
            throw new InvalidOperationException("Coverage context was attached twice.");
        var assets = Path.Combine(output, "assets");
        if (!File.Exists(Path.Combine(assets, "client.js")))
            throw new InvalidOperationException("Build the explicit test-only coverage assets first.");
        await context.ExposeFunctionAsync("__meteoCoverageEmit", (JsonElement payload) => Save(payload));
        await context.AddInitScriptAsync(Initialize);
        await context.RouteAsync("**/assets/react/*", async route =>
        {
            var file = Path.GetFileName(new Uri(route.Request.Url).AbsolutePath);
            if (file is "client.js" or "client.css")
                await route.FulfillAsync(new()
                {
                    Path = Path.Combine(assets, file),
                    ContentType = file.EndsWith(".js", StringComparison.Ordinal) ? "text/javascript" : "text/css"
                });
            else
                await route.ContinueAsync();
        });
        return CoverageProxy.Create(context, async () =>
        {
            try
            {
                await Capture(context);
            }
            finally
            {
                Contexts.TryRemove(context, out _);
            }
        });
    }

    private static void Save(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("coverage", out var coverage))
            throw new InvalidOperationException("Invalid browser coverage envelope.");
        if (!coverage.EnumerateObject().Any())
            return;
        var run = Environment.GetEnvironmentVariable("METEO_CLIENT_COVERAGE_RUN_DIR") ?? Output!;
        var directory = Path.Combine(run, "browser-raw");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json"), payload.GetRawText());
    }

    private static async Task Capture(IPage page)
    {
        if (page.IsClosed)
            return;
        foreach (var frame in page.Frames)
        {
            if (frame.IsDetached)
                continue;
            try
            {
                var payload = await frame.EvaluateAsync<JsonElement>(Snapshot);
                if (payload.ValueKind != JsonValueKind.Null)
                    Save(payload);
            }
            catch (PlaywrightException) when (page.IsClosed || frame.IsDetached)
            {
                // A detached frame can no longer execute code. pagehide also sends its snapshot.
            }
        }
    }

    private static async Task Capture(IBrowserContext context)
    {
        foreach (var page in context.Pages)
            await Capture(page);
    }

    private static async Task CaptureAll()
    {
        foreach (var context in Contexts.Keys)
            await Capture(context);
    }

    public class CoverageProxy : DispatchProxy
    {
        private object target = null!;
        private Func<Task> beforeClose = null!;

        public static T Create<T>(T target, Func<Task> beforeClose) where T : class
        {
            var proxy = DispatchProxy.Create<T, CoverageProxy>();
            var state = (CoverageProxy)(object)proxy;
            state.target = target;
            state.beforeClose = beforeClose;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(method);
            if (method.Name is "CloseAsync" or "DisposeAsync")
            {
                var closing = Close(method, args);
                return method.ReturnType == typeof(ValueTask) ? new ValueTask(closing) : closing;
            }
            if (target is IPage pageTarget && method.Name is "GotoAsync" or "ReloadAsync" or "GoBackAsync" or "GoForwardAsync")
                return Navigate(pageTarget, method, args);
            var result = Forward(method, args);
            return result switch
            {
                Task<IBrowserContext> context => Context(context),
                Task<IPage> page => Page(page),
                _ => result,
            };
        }

        private object? Forward(MethodInfo method, object?[]? args)
        {
            try
            {
                var originalArguments = args?.Select(argument => argument is CoverageProxy proxy ? proxy.target : argument).ToArray();
                return method.Invoke(target, originalArguments);
            }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }

        private async Task Close(MethodInfo method, object?[]? args)
        {
            try
            {
                await beforeClose();
            }
            finally
            {
                var result = Forward(method, args);
                if (result is Task task)
                    await task;
                else if (result is ValueTask valueTask)
                    await valueTask;
            }
        }

        private async Task<IResponse?> Navigate(IPage page, MethodInfo method, object?[]? args)
        {
            await Capture(page);
            return await (Task<IResponse?>)Forward(method, args)!;
        }

        private static async Task<IBrowserContext> Context(Task<IBrowserContext> context) =>
            await WrapContext(await context);

        private static async Task<IPage> Page(Task<IPage> page)
        {
            var result = await page;
            return Create(result, () => Capture(result));
        }
    }
}
