using System.Net;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

// Спільні обмеження й адаптери джерел реєструються разом із валідаторами параметрів.
internal static class WeatherDependencyInjection
{
    public static IServiceCollection AddWeatherProviders(this IServiceCollection services)
    {
        services
            .AddOptions<WeatherHttpOptions>()
            .BindConfiguration("WeatherHttp")
            .Validate(
                o =>
                    o.TimeoutSeconds is >= 1 and <= 7
                    && o.MaxResponseBytes is >= 1024 and <= 2097152
                    && o.MaxPoints is >= 1 and <= 1024
                    && o.MaxPendingRequests is >= 1 and <= 128
                    && o.OpenMeteoIntervalMs is >= 100 and <= 10000
                    && o.OpenWeatherIntervalMs is >= 1000 and <= 10000
                    && o.MetNorwayIntervalMs is >= 100 and <= 10000
                    && o.BackoffSeconds is >= 1 and <= 300
                    && o.WeatherApiIntervalMs is >= 1000 and <= 10000
                    && o.BackoffJitterMs is >= 0 and <= 5000,
                "Некоректні ресурсні обмеження WeatherHttp."
            )
            .ValidateOnStart();
        services
            .AddOptions<WeatherNormalizationOptions>()
            .BindConfiguration("WeatherNormalization")
            .Validate(
                o =>
                    new[]
                    {
                        o.MinTemperatureC,
                        o.MaxTemperatureC,
                        o.MinFeelsLikeC,
                        o.MaxFeelsLikeC,
                        o.MaxWindSpeedMs,
                        o.MinSeaLevelPressureHpa,
                        o.MaxSeaLevelPressureHpa,
                        o.MaxVisibilityM,
                    }.All(double.IsFinite)
                    && o.MinTemperatureC < o.MaxTemperatureC
                    && o.MinFeelsLikeC < o.MaxFeelsLikeC
                    && o.MaxWindSpeedMs > 0
                    && o.MinSeaLevelPressureHpa > 0
                    && o.MinSeaLevelPressureHpa < o.MaxSeaLevelPressureHpa
                    && o.MaxVisibilityM > 0,
                "Некоректні sanity-межі WeatherNormalization."
            )
            .ValidateOnStart();
        services.AddOptions<OpenMeteoOptions>().BindConfiguration("WeatherProviders:OpenMeteo").ValidateOnStart();
        services
            .AddOptions<OpenWeatherOptions>()
            .BindConfiguration("WeatherProviders:OpenWeather")
            .Validate(
                o =>
                    !o.Enabled
                    || string.IsNullOrWhiteSpace(o.ApiKey)
                    || o.ApiKey.Length is >= 16 and <= 256
                        && !o.ApiKey.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)),
                "Перевірте формат WeatherProviders:OpenWeather:ApiKey; значення не показується."
            )
            .ValidateOnStart();
        services
            .AddOptions<MetNorwayOptions>()
            .BindConfiguration("WeatherProviders:MetNorway")
            .Validate(
                o => !o.Enabled || o.HasValidIdentification(),
                "WeatherProviders:MetNorway:UserAgent потребує назви застосунку та справжнього контактного email/HTTPS URL; значення не показується."
            )
            .ValidateOnStart();
        services
            .AddOptions<WeatherApiOptions>()
            .BindConfiguration("WeatherProviders:WeatherApi")
            .Validate(
                o => o.ForecastDays is >= 1 and <= 7,
                "WeatherProviders:WeatherApi:ForecastDays має бути від 1 до 7; Free потребує 3."
            )
            .Validate(
                o =>
                    !o.Enabled
                    || string.IsNullOrWhiteSpace(o.ApiKey)
                    || o.ApiKey.Length is >= 16 and <= 256
                        && !o.ApiKey.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)),
                "Перевірте формат WeatherProviders:WeatherApi:ApiKey; значення не показується."
            )
            .ValidateOnStart();
        services
            .AddOptions<MetCacheOptions>()
            .BindConfiguration("MetCache")
            .Validate(
                o =>
                    o.MaxEntries is >= 1 and <= 1024
                    && o.InactiveDays is >= 1 and <= 365
                    && o.MinimumRequestIntervalMinutes is >= 180 and <= 1440,
                "Некоректні обмеження MetCache."
            )
            .ValidateOnStart();
        services.AddSingleton(p => new WeatherNormalizer(
            p.GetRequiredService<IOptions<WeatherNormalizationOptions>>().Value
        ));
        services.AddSingleton<WeatherProviderRunner>();
        services.AddSingleton<WeatherRequestGate>();
        services.AddSingleton<WeatherHttp>();
        services.AddSingleton<OpenMeteoMapper>();
        services.AddSingleton<OpenWeatherMapper>();
        services.AddSingleton<MetNorwayMapper>();
        services.AddSingleton<WeatherApiMapper>();
        services.AddSingleton<IMetResponseStore, SqlMetResponseStore>();
        services.AddSingleton<MetResponseCache>();
        Configure(services.AddHttpClient<OpenMeteoProvider>());
        Configure(services.AddHttpClient<OpenWeatherProvider>());
        Configure(services.AddHttpClient<MetNorwayProvider>());
        Configure(services.AddHttpClient<WeatherApiProvider>());
        services.AddTransient<IWeatherProvider>(p => p.GetRequiredService<OpenMeteoProvider>());
        services.AddTransient<IWeatherProvider>(p => p.GetRequiredService<OpenWeatherProvider>());
        services.AddTransient<IWeatherProvider>(p => p.GetRequiredService<MetNorwayProvider>());
        services.AddTransient<IWeatherProvider>(p => p.GetRequiredService<WeatherApiProvider>());
        return services;
    }

    // Часом керують власні бюджети; перенаправлення та журналювання HTTP вимкнено.
    private static void Configure(IHttpClientBuilder builder) =>
        builder
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() =>
                new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                }
            )
            .RemoveAllLoggers();
}
