using System.Net;
using Microsoft.Extensions.Time.Testing;
using MeteoAgregat.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using MeteoAgregat.Web.Authentication;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class RememberedSessionPolicyTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerTheory]
    [InlineData(14, -1, true)]
    [InlineData(14, 0, false)]
    public async Task RememberedIdleBoundaryDoesNotMoveOnRead(int days, int seconds, bool valid)
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        await host.Login(rememberMe: true);
        using var replay = host.ReplayClient(host.SavedCookie!);
        var start = host.Clock.GetUtcNow();
        host.Clock.SetUtcNow(start.AddDays(days).AddSeconds(seconds));
        Assert.Equal(
            valid ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
            (await replay.GetAsync("/api/auth/me")).StatusCode
        );
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var ticket = await db.AuthTickets.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user.Id);
        if (valid)
            Assert.NotNull(ticket);
        if (ticket is not null)
        {
            Assert.Equal(start, ticket.LastActivityAtUtc);
            Assert.Equal(start.AddDays(30), ticket.AbsoluteExpiresAtUtc);
        }
    }

    [SqlServerTheory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public async Task ActivityCannotExtendThirtyDayAbsoluteBoundary(int seconds, bool valid)
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        using var login = await host.Login(rememberMe: true);
        var start = host.Clock.GetUtcNow();
        var cookie = SetCookieHeaderValue
            .ParseList(login.Headers.GetValues("Set-Cookie").ToList())
            .Single(x => x.Name == AccountSecurity.CookieName);
        Assert.True(cookie.HttpOnly && cookie.Secure);
        Assert.Equal(SameSiteMode.Lax, cookie.SameSite);
        Assert.NotNull(cookie.Expires);
        Assert.InRange(Math.Abs((cookie.Expires.Value - start.AddDays(30)).TotalSeconds), 0, 1);
        using var replay = host.ReplayClient(host.SavedCookie!);
        for (var day = 10; day <= 20; day += 10)
        {
            host.Clock.SetUtcNow(start.AddDays(day));
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/activity")).StatusCode);
        }
        host.Clock.SetUtcNow(start.AddDays(30).AddSeconds(seconds));
        Assert.Equal(
            valid ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
            (await replay.GetAsync("/api/auth/me")).StatusCode
        );
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var ticket = await db.AuthTickets.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user.Id);
        if (valid)
            Assert.NotNull(ticket);
        if (ticket is not null)
            Assert.Equal(start.AddDays(30), ticket.AbsoluteExpiresAtUtc);
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OldTicketsKeepStoredAbsoluteAndUseCurrentIdle(bool atAbsolute)
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        var options = host.App.Services.GetRequiredService<IOptions<AccountOptions>>().Value;
        options.RememberIdleHours = 168;
        options.RememberAbsoluteDays = 14;
        await host.Register();
        await host.Login(rememberMe: true);
        var start = host.Clock.GetUtcNow();
        using var replay = host.ReplayClient(host.SavedCookie!);
        options.RememberIdleHours = 336;
        options.RememberAbsoluteDays = 30;
        if (atAbsolute)
        {
            host.Clock.SetUtcNow(start.AddDays(10));
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/activity")).StatusCode);
        }
        host.Clock.SetUtcNow(start.AddDays(atAbsolute ? 14 : 8));
        Assert.Equal(
            atAbsolute ? HttpStatusCode.Unauthorized : HttpStatusCode.OK,
            (await replay.GetAsync("/api/auth/me")).StatusCode
        );
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var ticket = await db.AuthTickets.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user.Id);
        if (!atAbsolute)
            Assert.NotNull(ticket);
        if (ticket is not null)
        {
            Assert.Equal(start.AddDays(14), ticket.AbsoluteExpiresAtUtc);
            Assert.Equal(atAbsolute ? start.AddDays(10) : start, ticket.LastActivityAtUtc);
        }
    }

    [SqlServerFact]
    public async Task RememberedLogoutRemovesServerTicketAndRejectsReplay()
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        await host.Login(rememberMe: true);
        using var replay = host.ReplayClient(host.SavedCookie!);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task PasswordResetRevokesRememberedTicketsOnBothDevices()
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        await host.Login(rememberMe: true);
        using var first = host.ReplayClient(host.SavedCookie!);
        using var other = host.App.CreateHttpsClient();
        await host.Login(client: other, rememberMe: true);
        using var second = host.ReplayClient(host.SavedCookie!);
        Assert.Equal(
            HttpStatusCode.Accepted,
            (await host.Send("POST", "/api/auth/forgot-password", new
            {
                email = host.Email
            })).StatusCode
        );
        using var anonymous = host.App.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.NoContent, (await host.Reset(client: anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset(client: anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: AccountTestHost.NewPassword)).StatusCode);
    }

    [SqlServerFact]
    public async Task OrdinaryDefaultsKeepSessionCookieAndThirtyMinuteIdle()
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        using var login = await host.Login();
        var cookie = SetCookieHeaderValue
            .ParseList(login.Headers.GetValues("Set-Cookie").ToList())
            .Single(x => x.Name == AccountSecurity.CookieName);
        Assert.Null(cookie.Expires);
        var start = host.Clock.GetUtcNow();
        using var replay = host.ReplayClient(host.SavedCookie!);
        host.Clock.SetUtcNow(start.AddMinutes(30).AddSeconds(-1));
        Assert.Equal(HttpStatusCode.OK, (await replay.GetAsync("/api/auth/me")).StatusCode);
        host.Clock.SetUtcNow(start.AddMinutes(30));
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task OrdinaryActivityDoesNotExtendTwelveHours()
    {
        await using var host = new AccountTestHost(
            sql.ConnectionString,
            clock: new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        );
        await host.Register();
        await host.Login();
        var start = host.Clock.GetUtcNow();
        for (var minute = 29; minute < 720; minute += 29)
        {
            host.Clock.SetUtcNow(start.AddMinutes(minute));
            Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/activity")).StatusCode);
        }
        using var replay = host.ReplayClient(host.SavedCookie!);
        host.Clock.SetUtcNow(start.AddHours(12).AddSeconds(-1));
        Assert.Equal(HttpStatusCode.OK, (await replay.GetAsync("/api/auth/me")).StatusCode);
        host.Clock.SetUtcNow(start.AddHours(12));
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }
}
