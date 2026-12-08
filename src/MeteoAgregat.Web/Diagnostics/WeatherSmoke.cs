using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;

namespace MeteoAgregat.Web.Diagnostics;

// Окремий діагностичний режим формує звіт про вибрані адаптери без запуску вебінтерфейсу.
public static class WeatherSmoke
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<int> RunAsync(IServiceProvider services, IConfiguration configuration)
    {
        using var activity = new Activity("MeteoAgregat.WeatherSmoke").SetIdFormat(ActivityIdFormat.W3C).Start();
        var selection = configuration["WeatherSmoke:Provider"] ?? "All";
        var providers = services
            .GetServices<IWeatherProvider>()
            .Where(p =>
                selection.Equals("All", StringComparison.OrdinalIgnoreCase)
                || p.Id.ToString().Equals(selection, StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        if (providers.Length == 0)
        {
            await Console.Error.WriteLineAsync("Оберіть All, OpenMeteo, OpenWeather, MetNorway або WeatherApi.");
            return 2;
        }

        WeatherRequest request;
        try
        {
            request = new(
                new Coordinates(
                    configuration.GetValue<decimal?>("WeatherSmoke:Latitude") ?? 50.4546m,
                    configuration.GetValue<decimal?>("WeatherSmoke:Longitude") ?? 30.5238m
                ),
                configuration.GetValue<int?>("WeatherSmoke:Altitude")
            );
        }
        catch (Exception exception) when (exception is LocationException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync("Некоректні координати WeatherSmoke.");
            return 2;
        }

        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            var results = await Task.WhenAll(providers.Select(p => p.GetForecastAsync(request, cancel.Token)));
            var clock = services.GetRequiredService<TimeProvider>();
            var report = new
            {
                checkedAtUtc = clock.GetUtcNow(),
                traceId = activity.Id,
                requestedProvidersSucceeded = results.All(r => r.IsSuccess),
                liveAcceptanceComplete = IsLiveAcceptanceComplete(results),
                providers = results.Select(r => new
                {
                    provider = r.Provider,
                    status = r.Status,
                    failure = r.Failure,
                    httpStatus = r.HttpStatusCode,
                    r.RetryAtUtc,
                    configurationAvailable = r.Status != ProviderStatus.NotConfigured,
                    source = r.Forecast?.Source.Transport.ToString() ?? "NoCurrentContribution",
                    forecast = r.Forecast is null ? null : Summarize(r.Forecast, clock.GetUtcNow()),
                }),
            };
            Console.WriteLine(JsonSerializer.Serialize(report, ReportJsonOptions));
            return results.Any(r => r.Status == ProviderStatus.NotConfigured) ? 2
                : results.All(r => r.IsSuccess) ? 0
                : 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    // Повнота перевірки потребує по одній успішній відповіді кожного з чотирьох джерел.
    public static bool IsLiveAcceptanceComplete(IReadOnlyList<ProviderResult> results) =>
        results.Select(r => r.Provider).ToHashSet().SetEquals(Enum.GetValues<WeatherProviderId>())
        && results.Select(r => r.Provider).Distinct().Count() == results.Count
        && results.All(r => r.IsSuccess);

    private static object Summarize(NormalizedForecast forecast, DateTimeOffset now)
    {
        var points = forecast.Points;
        var firstPoint = points.Count == 0 ? null : points[0];
        var lastPoint = points.Count == 0 ? null : points[^1];
        return new
        {
            forecast.RequestedCoordinates,
            forecast.RequestedAltitudeMeters,
            forecast.GridCoordinates,
            forecast.TimeZoneId,
            forecast.Source,
            forecast.Capabilities,
            pointCount = points.Count,
            periodCount = forecast.Periods.Count,
            firstAtUtc = firstPoint?.ValidAtUtc,
            lastAtUtc = lastPoint?.ValidAtUtc,
            futureHorizonHours = points.Count == 0 ? (double?)null : (points[^1].ValidAtUtc - now).TotalHours,
            stepCountsHours = points
                .Skip(1)
                .Zip(points, (a, b) => (a.ValidAtUtc - b.ValidAtUtc).TotalHours)
                .GroupBy(x => x)
                .ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Count()),
            periodCountsHours = forecast
                .Periods.GroupBy(p => (p.EndAtUtc - p.StartAtUtc).TotalHours)
                .ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Count()),
            metrics = Enum.GetValues<WeatherMetric>()
                .ToDictionary(
                    m => m.ToString(),
                    m => points.GroupBy(p => p.Quality[m]).ToDictionary(g => g.Key.ToString(), g => g.Count())
                ),
            firstPoint,
            lastPoint,
            forecast.Warnings,
        };
    }
}
