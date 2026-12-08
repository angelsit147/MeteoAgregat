using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather.Aggregation;
using MeteoAgregat.Infrastructure.Configuration;
using MeteoAgregat.Infrastructure.Forecasting;
using MeteoAgregat.Infrastructure.Geocoding;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Stores;
using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure;

// Композиція інфраструктури поєднує SQL, геокодування, прогнозування та облікові записи.
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();
        services
            .AddOptions<DatabaseOptions>()
            .BindConfiguration("Database")
            .Configure(o => o.ConnectionString = configuration.GetConnectionString("MeteoAgregat"))
            .ValidateOnStart();
        // Контекст БД створюється в області залежностей із налаштованими SQL-обмеженнями.
        services.AddDbContext<MeteoDbContext>(
            (provider, builder) =>
            {
                var database = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
                builder.UseSqlServer(database.ConnectionString, sql =>
                {
                    sql.UseCompatibilityLevel(160);
                    sql.CommandTimeout(database.CommandTimeoutSeconds);
                });
            }
        );
        services
            .AddOptions<GeocodingOptions>()
            .BindConfiguration("Geocoding")
            .Validate(
                o =>
                    o.TimeoutSeconds is >= 1 and <= 10
                    && o.CacheSeconds is >= 1 and <= 3600
                    && o.CacheCapacity is >= 1 and <= 1024
                    && o.MaxResponseBytes is >= 1024 and <= 1048576,
                "Некоректні обмеження геокодування."
            )
            .ValidateOnStart();
        services.AddSingleton<GeocodingCache>();
        services
            .AddHttpClient<IReverseGeocodingProvider, OpenWeatherReverseGeocodingClient>(client =>
                client.Timeout = Timeout.InfiniteTimeSpan
            )
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddScoped<LocationPreviewService>();
        services
            .AddHttpClient<IGeocodingProvider, OpenMeteoGeocodingClient>(client =>
                client.Timeout = Timeout.InfiniteTimeSpan
            )
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddScoped<ILocationStore, LocationStore>();
        services.AddScoped<IConfirmedLocationReader, LocationStore>();
        services
            .AddOptions<ForecastOptions>()
            .BindConfiguration("Forecast")
            .Validate(
                o =>
                    o.CollectionTimeoutSeconds is >= 1 and <= 7
                    && o.TotalTimeoutSeconds is >= 2 and <= 8
                    && o.ProcessingReserveMilliseconds is >= 100 and <= 1000
                    && o.CollectionTimeoutSeconds * 1000 + o.ProcessingReserveMilliseconds
                        <= o.TotalTimeoutSeconds * 1000,
                "Некоректні часові бюджети Forecast."
            )
            .ValidateOnStart();
        services.AddSingleton<WeatherConditionVoting>();
        services.AddSingleton<ConsensusCalculator>();
        services
            .AddOptions<ForecastCacheOptions>()
            .BindConfiguration("ForecastCache")
            .Validate(ForecastCacheOptions.IsValid, "Некоректні ліміти ForecastCache; TTL має бути 1–60 хв.")
            .ValidateOnStart();
        services.AddSingleton<ForecastCacheKeyFactory>();
        services.AddSingleton<ForecastCachePolicy>();
        services.AddSingleton<IForecastStore, ForecastStore>();
        // Спільний координатор оновлень також бере участь у завершенні роботи застосунку.
        services.AddSingleton<ForecastRefreshCoordinator>();
        services.AddHostedService(p => p.GetRequiredService<ForecastRefreshCoordinator>());
        services.AddHostedService<CleanupService>();
        services.AddScoped<ForecastCollector>();
        services.AddScoped<RefreshOperation>();
        services.AddScoped<IForecastService, ForecastService>();
        services.AddScoped<LocationService>();
        services.AddWeatherProviders();
        services.AddAccounts();
        return services;
    }
}
