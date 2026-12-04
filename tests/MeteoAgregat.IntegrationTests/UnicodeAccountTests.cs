using System.Net;
using System.Text;
using MeteoAgregat.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class UnicodeAccountTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task UnicodeRegistrationAndResetUseTheSameValidatorWithoutNormalization()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        using (var scope = host.App.Services.CreateScope())
            Assert.IsType<UnicodePasswordValidator>(
                Assert.Single(scope.ServiceProvider.GetServices<IPasswordValidator<ApplicationUser>>())
            );
        var original = "АаІі1!é";
        Assert.Equal(HttpStatusCode.Created, (await host.Register(password: original)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: original)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await host.Login(password: original.Normalize(NormalizationForm.FormC))).StatusCode
        );
        await host.Send("POST", "/api/auth/forgot-password", new
        {
            email = host.Email
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Reset(password: "АаІі1234")).StatusCode);
        var replacement = "ҐґЄє2!xyz";
        Assert.Equal(HttpStatusCode.NoContent, (await host.Reset(password: replacement)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: replacement)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Login(password: original)).StatusCode);
    }

    [SqlServerFact]
    public async Task LegacyHashRemainsUsableEvenWhenNewPolicyWouldRejectItsPassword()
    {
        await using var host = new AccountTestHost(sql.ConnectionString);
        var legacy = "Abcdef1ї";
        using (var scope = host.App.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = Guid.NewGuid().ToString("N"),
                Email = host.Email,
                DisplayName = "Тест",
                TermsVersion = "v1",
                TermsAcceptedAtUtc = host.Clock.GetUtcNow(),
                CreatedAtUtc = host.Clock.GetUtcNow(),
            };
            Assert.True(
                (await new PasswordValidator<ApplicationUser>().ValidateAsync(manager, user, legacy)).Succeeded
            );
            Assert.False((await new UnicodePasswordValidator(new()).ValidateAsync(manager, user, legacy)).Succeeded);
            user.PasswordHash = manager.PasswordHasher.HashPassword(user, legacy);
            Assert.True((await manager.CreateAsync(user)).Succeeded);
        }

        Assert.Equal(HttpStatusCode.OK, (await host.Login(password: legacy)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await host.Register(email: Guid.NewGuid().ToString("N") + "@example.invalid", password: legacy)).StatusCode
        );
    }
}
