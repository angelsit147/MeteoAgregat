using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.WeatherProviders.MetCaching;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

public sealed class MetNorwayProvider(
    HttpClient client,
    WeatherProviderRunner runner,
    MetResponseCache cache,
    IOptions<MetNorwayOptions> options
) : IWeatherProvider
{
    public WeatherProviderId Id => WeatherProviderId.MetNorway;

    public ProviderCapabilities Capabilities => WeatherCapabilities.MetNorway;

    public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken cancellationToken) =>
        runner.RunAsync(
            Id,
            request,
            async ct =>
            {
                if (
                    !options.Value.Enabled
                    || options.Value.GetHeaderValue() is not { } userAgent
                    || !options.Value.HasValidIdentification()
                )
                    return new(Id, ProviderStatus.NotConfigured, ProviderFailure.NotConfigured);
                return await cache.GetAsync(request, client, userAgent, ct);
            },
            cancellationToken
        );
}
