using MeteoAgregat.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using MeteoAgregat.Web.Authentication;
using Microsoft.Net.Http.Headers;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class AccountSessionUpgradeTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoginModeControlsCookieIdleLimitAndAbsoluteExpiry(bool rememberMe)
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            configure: services => services.Configure<AccountOptions>(o =>
            {
                o.RememberIdleHours = 168;
                o.RememberAbsoluteDays = 14;
            })
        );
        Assert.Equal(HttpStatusCode.Created, (await host.Register()).StatusCode);
        using var login = await host.Login(rememberMe: rememberMe);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = SetCookieHeaderValue
            .ParseList(login.Headers.GetValues("Set-Cookie").ToList())
            .Last(x => x.Name == AccountSecurity.CookieName);
        Assert.Equal(rememberMe, cookie.Expires.HasValue);
        Assert.True(cookie.HttpOnly && cookie.Secure);
        using var replay = host.ReplayClient(host.SavedCookie!);
        host.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(
            rememberMe ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
            (await replay.GetAsync("/api/auth/me")).StatusCode
        );
        if (!rememberMe)
            return;
        for (int elapsedDays = 6; elapsedDays <= 12; elapsedDays += 6)
        {
            host.Clock.Advance(TimeSpan.FromDays(6));
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/activity")).StatusCode);
        }

        host.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task RememberedSessionStillExpiresAfterSevenDaysOfInactivity()
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            configure: services => services.Configure<AccountOptions>(o =>
            {
                o.RememberIdleHours = 168;
                o.RememberAbsoluteDays = 14;
            })
        );
        await host.Register();
        await host.Login(rememberMe: true);
        using var replay = host.ReplayClient(host.SavedCookie!);
        host.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task PasswordChangeChecksCsrfAndPolicyThenRevokesTicketsAndOutstandingReset()
    {
        const string endpoint = "/api/auth/change-password";
        const string next = "ІїЄєҐґ1!";
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        using var second = host.App.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await host.Login(client: second, rememberMe: true)).StatusCode);
        var valid = new
        {
            currentPassword = AccountTestHost.Password,
            newPassword = next,
            confirmPassword = next,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(endpoint, valid)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "POST",
                    endpoint,
                    new
                    {
                        currentPassword = AccountTestHost.NewPassword,
                        newPassword = next,
                        confirmPassword = next,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await host.Send(
                    "POST",
                    endpoint,
                    new
                    {
                        currentPassword = AccountTestHost.Password,
                        newPassword = "abcdefgh",
                        confirmPassword = "abcdefgh",
                    }
                )
            ).StatusCode
        );
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", endpoint, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Login()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: next)).StatusCode);
    }
}
