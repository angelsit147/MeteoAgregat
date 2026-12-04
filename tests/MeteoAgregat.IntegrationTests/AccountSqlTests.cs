using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MeteoAgregat.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class AccountSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task RegisterHashSaltCookieMeLogoutAndReplay()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        Assert.Equal(HttpStatusCode.Created, (await host.Register()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        var other = Guid.NewGuid().ToString("N") + "@example.invalid";
        Assert.Equal(HttpStatusCode.Created, (await host.Register(other)).StatusCode);
        await using var db = sql.CreateContext();
        var first = await db.Users.SingleAsync(x => x.Email == host.Email);
        var second = await db.Users.SingleAsync(x => x.Email == other);
        Assert.True(first.PasswordHash is not null && first.PasswordHash != AccountTestHost.Password);
        Assert.True(first.PasswordHash != second.PasswordHash);
        var login = await host.Login();
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var flags = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-MeteoAgregat.Auth="));
        Assert.Contains("secure", flags, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", flags, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", flags, StringComparison.OrdinalIgnoreCase);
        var ticket = await db.AuthTickets.SingleAsync(x => x.UserId == first.Id);
        Assert.Equal(64, ticket.KeyHash.Length);
        Assert.True(ticket.ProtectedTicket.Length > 100);
        var me = await host.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.True(me.Headers.CacheControl!.NoStore);
        var body = await me.Content.ReadAsStringAsync();
        Assert.True(
            !body.Contains("securityStamp", StringComparison.OrdinalIgnoreCase)
                && !body.Contains("keyHash", StringComparison.OrdinalIgnoreCase)
        );
        var copy = host.SavedCookie!;
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/logout")).StatusCode);
        using var replay = host.ReplayClient(copy);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/logout")).StatusCode);
    }

    [SqlServerFact]
    public async Task ConcurrentCaseInsensitiveRegistrationHasOnlyOneWinner()
    {
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        var results = await Task.WhenAll(a.Register(), b.Register(a.Email.ToUpperInvariant()));
        Assert.Equal(
            new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            results.Select(x => x.StatusCode).OrderBy(x => (int)x)
        );
        await using var db = sql.CreateContext();
        Assert.Equal(1, await db.Users.CountAsync(x => x.NormalizedEmail == a.Email.ToUpperInvariant()));
    }

    [SqlServerFact]
    public async Task LoginUnknownAndWrongPasswordAreIdenticalAndLockoutUsesControlledClock()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        var unknown = await host.Login(Guid.NewGuid().ToString("N") + "@example.invalid");
        var wrong = await host.Login(password: "Incorrect!Password42");
        using var a = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync());
        using var b = JsonDocument.Parse(await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        Assert.Equal(a.RootElement.GetProperty("title").GetString(), b.RootElement.GetProperty("title").GetString());
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Login(password: "Incorrect!Password42")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Login()).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.OK, (await host.Login()).StatusCode);
    }

    [SqlServerTheory]
    [InlineData(1799, true)]
    [InlineData(1800, false)]
    [InlineData(1801, false)]
    public async Task IdleExpiryHasStrictBoundaryWithoutAutomaticMeRenewal(int seconds, bool valid)
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var original = await db.AuthTickets.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        host.Clock.Advance(TimeSpan.FromSeconds(seconds));
        var response = await host.Client.GetAsync("/api/auth/me");
        Assert.Equal(valid ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode);
        var row = await db.AuthTickets.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user.Id);
        if (row is not null)
            Assert.Equal(original.LastActivityAtUtc, row.LastActivityAtUtc);
        if (!valid)
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send("POST", "/api/auth/activity")).StatusCode);
    }

    [SqlServerFact]
    public async Task ActivityMovesIdleOnlyAndAbsoluteBoundaryRemainsStrict()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        host.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send("POST", "/api/auth/activity")).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var row = await db.AuthTickets.AsNoTracking().SingleAsync(x => x.UserId == user.Id);

        var prepared = await db
            .AuthTickets.Where(x => x.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastActivityAtUtc, row.AbsoluteExpiresAtUtc.AddMinutes(-1)));
        Assert.Equal(1, prepared);
        host.Clock.SetUtcNow(row.AbsoluteExpiresAtUtc);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task CsrfOriginIdentityAndRateLimitsAreEnforced()
    {
        await using var host = new AccountTestHost(sql.ConnectionString, configure: s =>
            Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<AccountOptions>(
                s,
                o => o.LoginPerMinute = 1
            )
        );
        var raw = new
        {
            displayName = "Тест",
            email = host.Email,
            password = AccountTestHost.Password,
            confirmPassword = AccountTestHost.Password,
            acceptedTerms = true,
            termsVersion = host
                .App.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MeteoAgregat.Infrastructure.Identity.AccountOptions>>()
                .Value.TermsVersion,
        };
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await host.Client.PostAsJsonAsync("/api/auth/register", raw)).StatusCode
        );
        await host.Register();
        var old = await host.Csrf();
        Assert.Equal(HttpStatusCode.OK, (await host.Login()).StatusCode);
        using var altered = new HttpRequestMessage(HttpMethod.Post, "/api/auth/activity");
        altered.Headers.Add("X-CSRF-TOKEN", old);
        altered.Content = System.Net.Http.Json.JsonContent.Create(new
        {
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.SendAsync(altered)).StatusCode);
        using var cross = new HttpRequestMessage(HttpMethod.Post, "/api/auth/activity");
        cross.Headers.Add("X-CSRF-TOKEN", await host.Csrf());
        cross.Headers.Add("Origin", "https://other.example.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(cross)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.Login()).StatusCode);
    }

    [SqlServerFact]
    public async Task ResetFlowIsSingleUseAndRevokesBothDeviceSessions()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var copy = host.SavedCookie!;
        using var other = host.App.CreateHttpsClient();
        await host.Login(client: other);
        var copy2 = host.SavedCookie!;
        var known = await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        var unknown = await host.Send(
            "POST",
            "/api/auth/forgot-password",
            new
            {
                email = Guid.NewGuid().ToString("N") + "@example.invalid"
            }
        );
        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        Assert.NotNull(host.Mail.Link);
        Assert.Equal("https://localhost:7243", host.Mail.Link.GetLeftPart(UriPartial.Authority));
        Assert.True(!(await known.Content.ReadAsStringAsync()).Contains(host.ResetToken(), StringComparison.Ordinal));
        using var anonymous = host.App.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.NoContent, (await host.Reset(client: anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset(client: anonymous)).StatusCode);
        using var a = host.ReplayClient(copy);
        using var b = host.ReplayClient(copy2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Login(password: AccountTestHost.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: AccountTestHost.NewPassword)).StatusCode);
    }

    [SqlServerFact]
    public async Task ConcurrentResetHasOneWinnerAndExpiredOrModifiedTokensFail()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        using var a = host.App.CreateHttpsClient();
        using var b = host.App.CreateHttpsClient();
        var results = await Task.WhenAll(host.Reset(client: a), host.Reset(client: b));
        Assert.Equal(
            new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest },
            results.Select(x => x.StatusCode).OrderBy(x => (int)x)
        );
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset(token: host.ResetToken() + "A")).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset()).StatusCode);
    }

    [SqlServerFact]
    public async Task EmailFailureIsNotAnAccountEnumerationChannel()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        host.Mail.Fail = true;
        var response = await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(!(await response.Content.ReadAsStringAsync()).Contains(host.Email, StringComparison.Ordinal));
    }

    [SqlServerFact]
    public async Task SameProtectedKeyRingAndSqlPreserveSessionAfterRestart()
    {
        var keys = Path.Combine(Path.GetTempPath(), "MeteoAgregat.Tests", Guid.NewGuid().ToString("N"));
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        string copy;
        await using (var first = new AccountTestHost(sql.ConnectionString, clock, keys))
        {
            await first.Register();
            await first.Login();
            copy = first.SavedCookie!;
        }

        await using var second = new AccountTestHost(sql.ConnectionString, clock, keys);
        using var replay = second.ReplayClient(copy);
        Assert.Equal(HttpStatusCode.OK, (await replay.GetAsync("/api/auth/me")).StatusCode);
        Assert.All(Directory.GetFiles(keys, "*.xml"), p => Assert.Contains("encryptedSecret", File.ReadAllText(p)));
        second.Client.DefaultRequestHeaders.Add("Cookie", copy);
        Assert.Equal(HttpStatusCode.NoContent, (await second.Send("POST", "/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerTheory]
    [InlineData("email")]
    [InlineData("name_empty")]
    [InlineData("name_long")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("confirm")]
    [InlineData("terms")]
    [InlineData("old_terms")]
    public async Task RegistrationValidatesEveryServerField(string invalid)
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        var body = new Dictionary<string, object?>
        {
            ["displayName"] = "Тестова користувачка",
            ["email"] = host.Email,
            ["password"] = AccountTestHost.Password,
            ["confirmPassword"] = AccountTestHost.Password,
            ["acceptedTerms"] = true,
            ["termsVersion"] = host
                .App.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MeteoAgregat.Infrastructure.Identity.AccountOptions>>()
                .Value.TermsVersion,
        };
        switch (invalid)
        {
            case "email":
                body["email"] = "invalid";
                break;
            case "name_empty":
                body["displayName"] = " ";
                break;
            case "name_long":
                body["displayName"] = new string('x', 81);
                break;
            case "short":
                body["password"] = body["confirmPassword"] = "Aa!1234";
                break;
            case "long":
                body["password"] = body["confirmPassword"] = new string('X', 129);
                break;
            case "confirm":
                body["confirmPassword"] = "different";
                break;
            case "terms":
                body["acceptedTerms"] = false;
                break;
            case "old_terms":
                body["termsVersion"] = "old";
                break;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send("POST", "/api/auth/register", body)).StatusCode);
        await using var db = sql.CreateContext();
        Assert.False(await db.Users.AnyAsync(x => x.Email == host.Email));
    }

    [SqlServerFact]
    public async Task LogoutRevokesOnlyCurrentDeviceAndLoginRotatesSession()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        var first = host.SavedCookie!;
        using var second = host.App.CreateHttpsClient();
        await host.Login(client: second);
        await host.Login();
        var rotated = host.SavedCookie!;
        Assert.True(first != rotated);
        using var replay = host.ReplayClient(first);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
        await host.Send("POST", "/api/auth/logout");
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task DeletedFutureOrDamagedSqlTicketIsNeverAuthorized()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var row = await db.AuthTickets.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        await db
            .AuthTickets.Where(x => x.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastActivityAtUtc, host.Clock.GetUtcNow().AddSeconds(1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        await db
            .AuthTickets.Where(x => x.UserId == user.Id)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.LastActivityAtUtc, row.LastActivityAtUtc)
                    .SetProperty(x => x.ProtectedTicket, new byte[] { 1, 2, 3 })
            );
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        await db.AuthTickets.Where(x => x.UserId == user.Id).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task SqlOutageFailsClosedForAuthAndProfileWithoutExceptionDisclosure()
    {
        await using var good = new AccountTestHost(sql.ConnectionString);
        await good.Register();
        await good.Login();
        await using var bad = new AccountTestHost(
            "Server=127.0.0.1,1;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=1"
        );
        using var replay = bad.ReplayClient(good.SavedCookie!);
        Assert.Equal(HttpStatusCode.OK, (await replay.GetAsync("/health/live")).StatusCode);
        foreach (var path in new[] { "/api/auth/me", "/api/profile", "/api/favorites" })
        {
            var response = await replay.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(!text.Contains("SqlException") && !text.Contains("127.0.0.1") && !text.Contains(good.Email));
        }
    }

    [SqlServerFact]
    public async Task ResetTokenCannotBeTransferredToAnotherOwner()
    {
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        await a.Register();
        await b.Register();
        await a.Send("POST", "/api/auth/forgot-password", new
        {
            email = a.Email
        });
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await b.Send(
                    "POST",
                    "/api/auth/reset-password",
                    new
                    {
                        email = b.Email,
                        token = a.ResetToken(),
                        newPassword = AccountTestHost.NewPassword,
                        confirmPassword = AccountTestHost.NewPassword,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(HttpStatusCode.OK, (await b.Login()).StatusCode);
    }

    [SqlServerFact]
    public async Task MeHealthAndPublicForecastLookupNeverMoveLastActivity()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        await host.Register();
        await host.Login();
        await using var db = sql.CreateContext();
        var user = await db.Users.SingleAsync(x => x.Email == host.Email);
        var before = await db.AuthTickets.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/health/live")).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await host.Client.GetAsync("/api/forecasts?locationId=" + Guid.NewGuid())).StatusCode
        );
        Assert.Equal(
            before.LastActivityAtUtc,
            (await db.AuthTickets.AsNoTracking().SingleAsync(x => x.UserId == user.Id)).LastActivityAtUtc
        );
    }
}
