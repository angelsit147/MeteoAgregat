using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MeteoAgregat.IntegrationTests;

[Collection("SqlServer")]
public sealed class AccessAuditSqlTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [SqlServerFact]
    public async Task PrivateRoutesEnforceOwnerCsrfOriginAndRevocationAtHttpBoundary()
    {
        await using var a = new AccountTestHost(sql.ConnectionString);
        await using var b = new AccountTestHost(sql.ConnectionString);
        foreach (var path in new[] { "/api/profile", "/api/favorites" })
        {
            var denied = await a.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.Contains("json", denied.Content.Headers.ContentType!.MediaType!);
        }

        await a.Register();
        await a.Login();
        await b.Register();
        await b.Login();
        var own = await a.Client.GetFromJsonAsync<JsonElement>("/api/profile");
        var other = await b.Client.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.NotEqual(own.GetProperty("userId"), other.GetProperty("userId"));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await a.Send(
                    "PUT",
                    "/api/profile",
                    new
                    {
                        displayName = "Foreign owner",
                        version = own.GetProperty("version").GetString(),
                        userId = other.GetProperty("userId").GetGuid(),
                    }
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await a.Client.PutAsJsonAsync(
                    "/api/profile",
                    new
                    {
                        displayName = "Without csrf",
                        version = own.GetProperty("version").GetString()
                    }
                )
            ).StatusCode
        );
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/profile");
        request.Headers.Add("Origin", "https://foreign.example.invalid");
        request.Headers.Add("X-CSRF-TOKEN", await a.Csrf());
        request.Content = JsonContent.Create(
            new
            {
                displayName = "Foreign origin",
                version = own.GetProperty("version").GetString()
            }
        );
        var forbidden = await a.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.DoesNotContain(b.Email, await forbidden.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var stillOther = await b.Client.GetFromJsonAsync<JsonElement>("/api/profile");
        Assert.Equal(other.GetProperty("version").GetString(), stillOther.GetProperty("version").GetString());
        var cookie = a.SavedCookie!;
        await a.Send("POST", "/api/auth/logout");
        using var replay = a.ReplayClient(cookie);
        foreach (var path in new[] { "/api/profile", "/api/favorites" })
        {
            var denied = await replay.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.DoesNotContain(a.Email, await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }
}
