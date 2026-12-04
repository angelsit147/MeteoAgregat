using System.Net;
using MeteoAgregat.Core.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MeteoAgregat.IntegrationTests;

[ApiController, Route("__test/account-denied")]
public sealed class AccountDeniedController : ControllerBase
{
    [HttpGet, Authorize(Policy = "AccountTestDenied")]
    public IActionResult Get() => Ok();
}

[Collection("SqlServer")]
public sealed class AccountSecuritySqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task ForbiddenIsJsonAndNeverRedirectsToHtmlLogin()
    {
        await using var host = new AccountTestHost(sql.ConnectionString, configure: s =>
            s.AddAuthorization(o => o.AddPolicy("AccountTestDenied", p => p.RequireClaim("test-never-granted")))
        );
        await host.Register();
        await host.Login();
        var response = await host.Client.GetAsync("/__test/account-denied");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [SqlServerFact]
    public async Task PasswordsTokensEmailAndSqlValuesAreAbsentFromLogs()
    {
        var logs = new Weather.LogCapture();
        await using var host = new AccountTestHost(sql.ConnectionString, configure: s =>
            s.AddLogging(b => b.AddProvider(logs))
        );
        await host.Register();
        await host.Register();
        await host.Login(password: "Incorrect!Password42");
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        var text = string.Join('\n', logs.Lines);
        Assert.True(!text.Contains(host.Email, StringComparison.OrdinalIgnoreCase), "Email leaked into logs.");
        Assert.True(!text.Contains(AccountTestHost.Password, StringComparison.Ordinal), "Password leaked into logs.");
        Assert.True(!text.Contains(host.ResetToken(), StringComparison.Ordinal), "Reset token leaked into logs.");
    }
}
