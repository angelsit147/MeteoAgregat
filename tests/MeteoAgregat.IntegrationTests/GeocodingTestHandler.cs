using System.Net;
using System.Text;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Infrastructure.Geocoding;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

public sealed class GeocodingTestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    : HttpMessageHandler
{
    private int calls;

    public int Calls => calls;

    public const string City = """
        {"id":703448,"name":"Київ","latitude":50.45466,"longitude":30.5238,
         "admin1":"Місто Київ","country":"Україна","country_code":"UA","timezone":"Europe/Kyiv","feature_code":"PPLC"}
        """;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Interlocked.Increment(ref calls);
        Assert.Equal("https", request.RequestUri!.Scheme);
        Assert.Equal("geocoding-api.open-meteo.com", request.RequestUri.Host);
        return send(request, cancellationToken);
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    public void Configure(IServiceCollection services)
    {
        services
            .AddHttpClient<IGeocodingProvider, OpenMeteoGeocodingClient>()
            .ConfigurePrimaryHttpMessageHandler(() => this);
        services.Configure<GeocodingOptions>(o => o.TimeoutSeconds = 1);
    }
}
