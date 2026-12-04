using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Web.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests.Diagnostics;

[Collection("SqlServer")]
[Trait("Category", "Diagnostics")]
public sealed class WeatherSmokeContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("All", 4, true)]
    [InlineData("openweather", 1, false)]
    public async Task SuccessfulReportPreservesSelectionCoordinatesAndDiagnosticJson(
        string selection,
        int providerCount,
        bool complete
    )
    {
        var providers = Providers();
        var settings = new Dictionary<string, string?> { ["WeatherSmoke:Provider"] = selection };
        if (!complete)
        {
            settings["WeatherSmoke:Latitude"] = "49.84";
            settings["WeatherSmoke:Longitude"] = "24.03";
            settings["WeatherSmoke:Altitude"] = "296";
        }

        var result = await Run(providers, settings);
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Error);
        using var json = JsonDocument.Parse(result.Output);
        var report = json.RootElement;
        Assert.Equal(Now, report.GetProperty("checkedAtUtc").GetDateTimeOffset());
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", report.GetProperty("traceId").GetString()!);
        Assert.False(report.TryGetProperty("CheckedAtUtc", out _));
        Assert.True(report.GetProperty("requestedProvidersSucceeded").GetBoolean());
        Assert.Equal(complete, report.GetProperty("liveAcceptanceComplete").GetBoolean());
        var rows = report.GetProperty("providers").EnumerateArray().ToArray();
        Assert.Equal(providerCount, rows.Length);
        var expectedNames = complete
            ? new[] { "OpenMeteo", "OpenWeather", "MetNorway", "WeatherApi" }
            : new[] { "OpenWeather" };
        Assert.Equal(expectedNames, rows.Select(row => row.GetProperty("provider").GetString()));
        var called = providers.Where(provider => provider.Calls == 1).ToArray();
        Assert.Equal(providerCount, called.Length);
        Assert.All(providers.Except(called), provider => Assert.Equal(0, provider.Calls));
        Assert.All(called, provider =>
        {
            Assert.Equal(new Coordinates(complete ? 50.4546m : 49.84m, complete ? 30.5238m : 24.03m), provider.Request!.Coordinates);
            Assert.Equal(complete ? null : (int?)296, provider.Request.AltitudeMeters);
            Assert.True(provider.Token.CanBeCanceled);
            Assert.Contains(provider.TraceId!, report.GetProperty("traceId").GetString()!);
        });
        foreach (var row in rows)
        {
            Assert.Equal("Success", row.GetProperty("status").GetString());
            Assert.Equal("None", row.GetProperty("failure").GetString());
            Assert.True(row.GetProperty("configurationAvailable").GetBoolean());
            Assert.Equal("Download", row.GetProperty("source").GetString());
            var forecast = row.GetProperty("forecast");
            Assert.Equal(2, forecast.GetProperty("pointCount").GetInt32());
            Assert.Equal(1, forecast.GetProperty("periodCount").GetInt32());
            Assert.Equal("Etc/UTC", forecast.GetProperty("timeZoneId").GetString());
            Assert.Equal(Now, forecast.GetProperty("firstAtUtc").GetDateTimeOffset());
            Assert.Equal(Now.AddHours(3), forecast.GetProperty("lastAtUtc").GetDateTimeOffset());
            Assert.Equal(3, forecast.GetProperty("futureHorizonHours").GetDouble());
            Assert.Equal(1, forecast.GetProperty("stepCountsHours").GetProperty("3").GetInt32());
            Assert.Equal(1, forecast.GetProperty("periodCountsHours").GetProperty("3").GetInt32());
            Assert.Equal(2, forecast.GetProperty("metrics").GetProperty("Temperature").GetProperty("Available").GetInt32());
            Assert.Equal(10, forecast.GetProperty("firstPoint").GetProperty("temperatureC").GetDouble());
            Assert.Equal(12, forecast.GetProperty("lastPoint").GetProperty("temperatureC").GetDouble());
            Assert.Equal("Clear", forecast.GetProperty("firstPoint").GetProperty("condition").GetString());
        }
    }

    [Theory]
    [InlineData(ProviderStatus.Failed, ProviderFailure.UpstreamUnavailable, 1, true)]
    [InlineData(ProviderStatus.NotConfigured, ProviderFailure.NotConfigured, 2, false)]
    public async Task IncompleteResultsKeepSuccessfulSummariesAndReturnAnHonestExitCode(
        ProviderStatus status,
        ProviderFailure failure,
        int expectedExit,
        bool configured
    )
    {
        var providers = Providers();
        providers[^1].Failure = new(
            WeatherProviderId.WeatherApi,
            status,
            failure,
            HttpStatusCode: configured ? 503 : null,
            RetryAtUtc: configured ? Now.AddMinutes(10) : null
        );
        var result = await Run(providers, []);
        Assert.Equal(expectedExit, result.ExitCode);
        Assert.Empty(result.Error);
        Assert.All(providers, provider => Assert.Equal(1, provider.Calls));
        using var json = JsonDocument.Parse(result.Output);
        var report = json.RootElement;
        Assert.False(report.GetProperty("requestedProvidersSucceeded").GetBoolean());
        Assert.False(report.GetProperty("liveAcceptanceComplete").GetBoolean());
        var rows = report.GetProperty("providers").EnumerateArray().ToArray();
        Assert.Equal(4, rows.Length);
        Assert.All(rows[..3], row => Assert.Equal(2, row.GetProperty("forecast").GetProperty("pointCount").GetInt32()));
        var unavailable = rows[^1];
        Assert.Equal("WeatherApi", unavailable.GetProperty("provider").GetString());
        Assert.Equal(configured ? "Failed" : "NotConfigured", unavailable.GetProperty("status").GetString());
        Assert.Equal(configured ? "UpstreamUnavailable" : "NotConfigured", unavailable.GetProperty("failure").GetString());
        Assert.Equal(configured, unavailable.GetProperty("configurationAvailable").GetBoolean());
        Assert.Equal("NoCurrentContribution", unavailable.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, unavailable.GetProperty("forecast").ValueKind);
        if (configured)
        {
            Assert.Equal(503, unavailable.GetProperty("httpStatus").GetInt32());
            Assert.Equal(Now.AddMinutes(10), unavailable.GetProperty("retryAtUtc").GetDateTimeOffset());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, unavailable.GetProperty("httpStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, unavailable.GetProperty("retryAtUtc").ValueKind);
        }
    }

    [Fact]
    public async Task UnknownProviderIsAConfigurationErrorWithoutCallingAnyProvider()
    {
        var providers = Providers();
        var result = await Run(providers, new()
        {
            ["WeatherSmoke:Provider"] = "unknown"
        });
        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Equal("Оберіть All, OpenMeteo, OpenWeather, MetNorway або WeatherApi.", result.Error.Trim());
        Assert.All(providers, provider => Assert.Equal(0, provider.Calls));
    }

    [Theory]
    [InlineData("WeatherSmoke:Latitude", "91")]
    [InlineData("WeatherSmoke:Longitude", "181")]
    [InlineData("WeatherSmoke:Latitude", "invalid")]
    public async Task InvalidCoordinateConfigurationFailsBeforeAnyProviderCall(string key, string value)
    {
        var providers = Providers();
        var result = await Run(providers, new()
        {
            [key] = value
        });
        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Equal("Некоректні координати WeatherSmoke.", result.Error.Trim());
        Assert.DoesNotContain(value, result.Error);
        Assert.All(providers, provider => Assert.Equal(0, provider.Calls));
    }

    private static ControlledProvider[] Providers() =>
        Enum.GetValues<WeatherProviderId>().Select(id => new ControlledProvider(id)).ToArray();

    private static async Task<(int ExitCode, string Output, string Error)> Run(
        ControlledProvider[] providers,
        Dictionary<string, string?> settings
    )
    {
        var registrations = new ServiceCollection().AddSingleton<TimeProvider>(new FakeTimeProvider(Now));
        foreach (var provider in providers)
            registrations.AddSingleton<IWeatherProvider>(provider);
        using var services = registrations.BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var previousOutput = Console.Out;
        var previousError = Console.Error;
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            var exit = await WeatherSmoke.RunAsync(services, configuration);
            return (exit, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetOut(previousOutput);
            Console.SetError(previousError);
        }
    }

    private sealed class ControlledProvider(WeatherProviderId id) : IWeatherProvider
    {
        public WeatherProviderId Id => id;
        public ProviderCapabilities Capabilities
        {
            get;
        } =
            new(
                Enum.GetValues<WeatherMetric>().ToHashSet(),
                true,
                true,
                1,
                "UTC 3h",
                "controlled test",
                "https://example.invalid/"
            );
        public int Calls
        {
            get; private set;
        }
        public WeatherRequest? Request
        {
            get; private set;
        }
        public CancellationToken Token
        {
            get; private set;
        }
        public string? TraceId
        {
            get; private set;
        }
        public ProviderResult? Failure
        {
            get; set;
        }

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            Request = request;
            Token = cancellationToken;
            TraceId = Activity.Current?.TraceId.ToString();
            if (Failure is not null)
                return Task.FromResult(Failure);
            var quality = Enum.GetValues<WeatherMetric>().ToDictionary(metric => metric, _ => MetricQuality.Available);
            var point = new NormalizedForecastPoint(
                Now, 10, 9, 4.5, 60, 20, 1013, 12000, WeatherCondition.Clear, true, "test", quality
            );
            var forecast = new NormalizedForecast(
                id,
                request.Coordinates,
                request.Coordinates,
                "Etc/UTC",
                new(Now, Now, Now, Now.AddHours(1), null, WeatherTransport.Download, 200),
                Capabilities,
                [point, point with { ValidAtUtc = Now.AddHours(3), TemperatureC = 12 }],
                [new(Now, Now.AddHours(3), WeatherCondition.Clear, true, "test", MetricQuality.Available)],
                new Dictionary<string, int>(),
                request.AltitudeMeters
            );
            return Task.FromResult(new ProviderResult(id, ProviderStatus.Success, ProviderFailure.None, forecast));
        }
    }
}
