using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

public sealed class ApplicationFactory(
    string? connection = null,
    string environment = "Development",
    Action<IServiceCollection>? configure = null
) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "MeteoAgregat.sln")))
            root = root.Parent;
        if (root is null)
            throw new InvalidOperationException("Test repository root not found.");
        builder.UseContentRoot(Path.Combine(root.FullName, "src", "MeteoAgregat.Web"));
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration(
            (_, configuration) =>
                configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:MeteoAgregat"] = connection ?? string.Empty,
                        ["Database:HealthTimeoutSeconds"] = "1",
                        ["AllowedHosts"] = "localhost",
                    }
                )
        );
        builder.ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(DiagnosticsController).Assembly);
            services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = 7243);
            services.AddDbContext<MeteoDbContext>(options =>
                options.AddInterceptors(SqlDiagnostics.Instance, SqlConnectionDiagnostics.Instance)
            );
            configure?.Invoke(services);
        });
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
}
