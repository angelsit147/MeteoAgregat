using MeteoAgregat.Infrastructure.WeatherProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.IntegrationTests.Weather;

[Trait("Category", "Weather")]
public sealed class WeatherConfigurationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidActiveCredentialsFailStartupWithoutEchoingValue(bool met)
    {
        const string sensitive = "private-configuration-sentinel\r\nInjected";
        await using var factory = new ApplicationFactory(configure: services =>
        {
            if (met)
                services.Configure<MetNorwayOptions>(o => o.UserAgent = sensitive);
            else
                services.Configure<OpenWeatherOptions>(o => o.ApiKey = sensitive);
        });
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateHttpsClient());
        Assert.DoesNotContain(sensitive, exception.Message);
        Assert.Contains(
            met ? "WeatherProviders:MetNorway:UserAgent" : "WeatherProviders:OpenWeather:ApiKey",
            exception.Message
        );
    }
}
