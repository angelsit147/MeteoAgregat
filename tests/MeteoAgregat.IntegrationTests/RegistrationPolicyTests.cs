using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.IntegrationTests;

public sealed class RegistrationPolicyTests
{
    [Theory]
    [InlineData(129, 1)]
    [InlineData(8, 129)]
    public async Task ImpossibleIdentityPolicyFailsAtStartup(int minimum, int unique)
    {
        await using var app = new ApplicationFactory(configure: s =>
            s.Configure<IdentityOptions>(o =>
            {
                o.Password.RequiredLength = minimum;
                o.Password.RequiredUniqueChars = unique;
            })
        );
        Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BootstrapReadsActualIdentityPolicyIncludingCustomizedFlags(bool custom)
    {
        await using var app = new ApplicationFactory(configure: s =>
        {
            if (custom)
                s.Configure<IdentityOptions>(o =>
                {
                    o.Password.RequiredLength = 12;
                    o.Password.RequiredUniqueChars = 3;
                    o.Password.RequireUppercase = false;
                    o.Password.RequireNonAlphanumeric = false;
                });
        });
        using var client = app.CreateHttpsClient();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        var actual = json.GetProperty("passwordPolicy");
        var p = app.Services.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;
        Assert.Equal(
            Math.Max(AccountValidation.MinPasswordLength, p.RequiredLength),
            actual.GetProperty("minimumLength").GetInt32()
        );
        Assert.Equal(AccountValidation.MaxPasswordLength, actual.GetProperty("maximumLength").GetInt32());
        Assert.Equal(p.RequireUppercase, actual.GetProperty("requireUppercase").GetBoolean());
        Assert.Equal(p.RequireLowercase, actual.GetProperty("requireLowercase").GetBoolean());
        Assert.Equal(p.RequireDigit, actual.GetProperty("requireDigit").GetBoolean());
        Assert.Equal(p.RequireNonAlphanumeric, actual.GetProperty("requireNonAlphanumeric").GetBoolean());
        Assert.Equal(p.RequiredUniqueChars, actual.GetProperty("requiredUniqueCharacters").GetInt32());
        Assert.Equal(5, json.GetProperty("favoriteLimit").GetInt32());
    }
}

[Collection("SqlServer")]
public sealed class RegistrationConsentSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task CurrentConsentIsStoredAndLegacyConsentDoesNotPreventLogin()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        var bootstrap = await host.Client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        Assert.Equal("v2", bootstrap.GetProperty("termsVersion").GetString());
        foreach (var pair in new[] { (true, "v1"), (false, "v2") })
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (
                    await host.Send(
                        "POST",
                        "/api/auth/register",
                        new
                        {
                            displayName = "Тест",
                            email = host.Email,
                            password = AccountTestHost.Password,
                            confirmPassword = AccountTestHost.Password,
                            acceptedTerms = pair.Item1,
                            termsVersion = pair.Item2,
                        }
                    )
                ).StatusCode
            );
        await using var db = sql.CreateContext();
        Assert.False(await db.Users.AnyAsync(x => x.Email == host.Email));
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Register(password: "weakpass")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Register()).StatusCode);
        var row = await db.Users.SingleAsync(x => x.Email == host.Email);
        Assert.Equal("v2", row.TermsVersion);
        row.TermsVersion = "v1";
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await host.Login()).StatusCode);
    }
}
