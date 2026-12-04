using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Web.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace MeteoAgregat.IntegrationTests;

internal sealed class TestMailbox : IEmailSender
{
    public Uri? Link;
    public string? Recipient;
    public bool Fail;

    public TaskCompletionSource Delivered
    {
        get; private set;
    } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ExpectDelivery() => Delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task SendResetAsync(string recipient, Uri link, CancellationToken token)
    {
        if (Fail)
            throw new EmailDeliveryException();
        Recipient = recipient;
        Link = link;
        Delivered.TrySetResult();
        return Task.CompletedTask;
    }
}

internal sealed class AccountTestHost : IAsyncDisposable
{
    public const string Password = "Fixture!Password42";
    public const string NewPassword = "Updated!Password43";

    public string Email { get; } = Guid.NewGuid().ToString("N") + "@example.invalid";
    public FakeTimeProvider Clock
    {
        get;
    }
    public TestMailbox Mail
    {
        get;
    }
    public ApplicationFactory App
    {
        get;
    }
    public HttpClient Client
    {
        get;
    }
    public string? SavedCookie
    {
        get; private set;
    }

    public AccountTestHost(
        string connection,
        FakeTimeProvider? clock = null,
        string? keys = null,
        TestMailbox? mail = null,
        Action<IServiceCollection>? configure = null
    )
    {
        Clock = clock ?? new(DateTimeOffset.UtcNow);
        Mail = mail ?? new();
        App = new(connection, configure: services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IEmailSender>(Mail);
            services.RemoveAll<IWeatherProvider>();
            foreach (var id in Enum.GetValues<WeatherProviderId>())
                services.AddSingleton<IWeatherProvider>(new NoWeather(id));
            services.Configure<AccountOptions>(o =>
            {
                o.RegisterPerMinute = 120;
                o.LoginPerMinute = 120;
                o.ForgotPerMinute = 120;
                o.ResetPerMinute = 120;
                o.ActivityPerMinute = 120;
                o.DeletePerMinute = 120;
            });
            if (keys is not null)
            {
                var protection = services
                    .AddDataProtection()
                    .SetApplicationName("MeteoAgregat")
                    .PersistKeysToFileSystem(Directory.CreateDirectory(keys));
                if (OperatingSystem.IsWindows())
                    protection.ProtectKeysWithDpapi();
                else
                    throw new PlatformNotSupportedException("This fixture requires Windows DPAPI.");
            }

            configure?.Invoke(services);
        });
        Client = App.CreateHttpsClient();
    }

    public async Task<string> Csrf(HttpClient? client = null)
    {
        var response = await (client ?? Client).GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("requestToken").GetString()!;
    }

    public async Task<HttpResponseMessage> Send(
        string method,
        string path,
        object? body = null,
        HttpClient? client = null
    )
    {
        var c = client ?? Client;
        var csrf = await Csrf(c);
        var expect =
            path == "/api/auth/forgot-password"
            && !Mail.Fail
            && body?.GetType().GetProperty("email")?.GetValue(body) as string == Email;
        if (expect)
            Mail.ExpectDelivery();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        var response = await c.SendAsync(request);
        if (expect && response.StatusCode == HttpStatusCode.Accepted)
            await Mail.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return response;
    }

    public Task<HttpResponseMessage> Register(string? email = null, string? password = null) =>
        Send(
            "POST",
            "/api/auth/register",
            new
            {
                displayName = "Тестова користувачка",
                email = email ?? Email,
                password = password ?? Password,
                confirmPassword = password ?? Password,
                acceptedTerms = true,
                termsVersion = App
                    .Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AccountOptions>>()
                    .Value.TermsVersion,
            }
        );

    public async Task<HttpResponseMessage> Login(
        string? email = null,
        string? password = null,
        HttpClient? client = null,
        bool rememberMe = false
    )
    {
        var response = await Send(
            "POST",
            "/api/auth/login",
            new
            {
                email = email ?? Email,
                password = password ?? Password,
                rememberMe,
            },
            client
        );
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            SavedCookie = cookies
                .LastOrDefault(x => x.StartsWith(AccountSecurity.CookieName + "=", StringComparison.Ordinal))
                ?.Split(';')[0];
        return response;
    }

    public HttpClient ReplayClient(string cookie)
    {
        var c = App.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
                AllowAutoRedirect = false,
            }
        );
        c.DefaultRequestHeaders.Add("Cookie", cookie);
        return c;
    }

    public string ResetToken()
    {
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(Mail.Link!.Query);
        return query["token"].ToString();
    }

    public Task<HttpResponseMessage> Reset(string? token = null, string? password = null, HttpClient? client = null) =>
        Send(
            "POST",
            "/api/auth/reset-password",
            new
            {
                email = Email,
                token = token ?? ResetToken(),
                newPassword = password ?? NewPassword,
                confirmPassword = password ?? NewPassword,
            },
            client
        );

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
    }

    private sealed class NoWeather(WeatherProviderId id) : IWeatherProvider
    {
        public WeatherProviderId Id => id;

        public ProviderCapabilities Capabilities => ForecastsHttpTests.Fixture(id).Forecast!.Capabilities;

        public Task<ProviderResult> GetForecastAsync(WeatherRequest request, CancellationToken token) =>
            throw new InvalidOperationException("Account tests must not invoke weather providers.");
    }
}
