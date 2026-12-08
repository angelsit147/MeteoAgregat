using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Identity;

// SQL-сховище квитків поєднує відкликання сеансу, часові межі та Data Protection.
public sealed class SqlTicketStore(
    IServiceScopeFactory scopes,
    IDataProtectionProvider protection,
    TimeProvider clock,
    IOptions<AccountOptions> options
) : ITicketStore
{
    public const string SessionHashClaim = "MeteoAgregat.SessionHash";
    private readonly IDataProtector protector = protection.CreateProtector("MeteoAgregat.SqlTicket.v1");

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public Task<string> StoreAsync(AuthenticationTicket ticket) => Store(ticket, CancellationToken.None);

    public Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext context, CancellationToken token) =>
        Store(ticket, token);

    // Відомості користувача переносяться в захищений серверний квиток із випадковим ключем.
    private Task<string> Store(AuthenticationTicket ticket, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            var userId = UserId(ticket.Principal);
            // Випадковий ключ сеансу передається клієнту, а в базі зберігається його хеш.
            var key = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var hash = Hash(key);
            var principal = new ClaimsPrincipal(ticket.Principal.Identities.Select(x => new ClaimsIdentity(x)));
            var identity = (ClaimsIdentity)principal.Identity!;
            foreach (var old in identity.FindAll(SessionHashClaim).ToArray())
                identity.RemoveClaim(old);
            identity.AddClaim(new(SessionHashClaim, hash));
            var now = clock.GetUtcNow();
            var props = new AuthenticationProperties(
                ticket.Properties.Items.ToDictionary(),
                ticket.Properties.Parameters.ToDictionary()
            )
            {
                IssuedUtc = now,
                ExpiresUtc = now.Add(options.Value.AbsoluteLimit(ticket.Properties.IsPersistent)),
                AllowRefresh = false,
                IsPersistent = ticket.Properties.IsPersistent,
            };

            var absolute = props.ExpiresUtc!.Value;
            // Серіалізований квиток автентифікації шифрується засобами Data Protection.
            var protectedTicket = protector.Protect(
                TicketSerializer.Default.Serialize(new(principal, props, ticket.AuthenticationScheme))
            );
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var user = await db
                .Users.Where(x => x.Id == userId)
                .Select(x => new { x.SecurityStamp, x.LockoutEnd })
                .SingleOrDefaultAsync(token);
            if (
                user is null
                || user.LockoutEnd > now
                || user.SecurityStamp != principal.FindFirstValue("AspNet.Identity.SecurityStamp")
            )
                throw new AccountException(AccountError.Unauthorized);
            db.AuthTickets.Add(
                new()
                {
                    KeyHash = hash,
                    UserId = userId,
                    ProtectedTicket = protectedTicket,
                    CreatedAtUtc = now,
                    LastActivityAtUtc = now,
                    AbsoluteExpiresAtUtc = absolute,
                    IsPersistent = props.IsPersistent,
                }
            );
            await db.SaveChangesAsync(token);
            return key;
        });

    public Task<AuthenticationTicket?> RetrieveAsync(string key) => Retrieve(key, CancellationToken.None);

    public Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext context, CancellationToken token) =>
        Retrieve(key, token);

    // Сеанс відновлюється лише за чинного квитка та наявного користувача.
    private Task<AuthenticationTicket?> Retrieve(string key, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            if (key.Length is < 32 or > 128)
                return null;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var hash = Hash(key);
            var row = await db.AuthTickets.AsNoTracking().SingleOrDefaultAsync(x => x.KeyHash == hash, token);
            if (row is null || !Alive(row, clock.GetUtcNow()))
                return null;
            AuthenticationTicket ticket;
            try
            {
                // Квиток розшифровується лише після перевірки часових меж збереженого сеансу.
                ticket = TicketSerializer.Default.Deserialize(protector.Unprotect(row.ProtectedTicket))!;
            }
            catch (Exception e) when (e is CryptographicException or FormatException or IOException)
            {
                return null;
            }

            if (
                ticket is null
                || !Guid.TryParse(ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                || id != row.UserId
                || ticket.Principal.FindFirstValue(SessionHashClaim) != hash
                || ticket.Properties.ExpiresUtc != row.AbsoluteExpiresAtUtc
                || ticket.Properties.IsPersistent != row.IsPersistent
            )
                return null;
            var user = await db
                .Users.AsNoTracking()
                .Where(x => x.Id == row.UserId)
                .Select(x => new { x.SecurityStamp, x.LockoutEnd })
                .SingleOrDefaultAsync(token);
            return
                user is not null
                && (user.LockoutEnd is null || user.LockoutEnd <= clock.GetUtcNow())
                && user.SecurityStamp == ticket.Principal.FindFirstValue("AspNet.Identity.SecurityStamp")
                ? ticket
                : null;
        });

    public Task RemoveAsync(string key) => Remove(key, CancellationToken.None);

    public Task RemoveAsync(string key, HttpContext context, CancellationToken token) => Remove(key, token);

    // Видалення серверного квитка робить відповідний ключ сеансу непридатним.
    private async Task Remove(string key, CancellationToken token) =>
        await AccountDatabase.Guard(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            await db.AuthTickets.Where(x => x.KeyHash == Hash(key)).ExecuteDeleteAsync(token);
            return true;
        });

    // Звичайне читання сеансу не подовжує його строк неактивності.
    public Task RenewAsync(string key, AuthenticationTicket ticket) => Task.CompletedTask;

    public Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext context, CancellationToken token) =>
        Task.CompletedTask;

    public Task ActivityAsync(ClaimsPrincipal principal, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            var id = UserId(principal);
            var hash = principal.FindFirstValue(SessionHashClaim)
                ?? throw new AccountException(AccountError.Unauthorized);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeteoDbContext>();
            var now = clock.GetUtcNow();
            var idle = now - options.Value.IdleLimit(false);
            var rememberedIdle = now - options.Value.IdleLimit(true);
            // Строк неактивності оновлюється лише явним запитом активності чинного сеансу.
            var changed = await db
                .AuthTickets.Where(x =>
                    x.KeyHash == hash
                    && x.UserId == id
                    && x.CreatedAtUtc <= now
                    && x.LastActivityAtUtc <= now
                    && x.LastActivityAtUtc > (x.IsPersistent ? rememberedIdle : idle)
                    && x.AbsoluteExpiresAtUtc > now
                )
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastActivityAtUtc, now), token);
            if (changed != 1)
                throw new AccountException(AccountError.Unauthorized);
            return true;
        });

    private bool Alive(AuthTicket row, DateTimeOffset now) =>
        row.CreatedAtUtc <= row.LastActivityAtUtc
        && row.LastActivityAtUtc <= now
        && row.AbsoluteExpiresAtUtc <= row.CreatedAtUtc.Add(options.Value.AbsoluteLimit(row.IsPersistent))
        && row.AbsoluteExpiresAtUtc > now
        && row.LastActivityAtUtc.Add(options.Value.IdleLimit(row.IsPersistent)) > now;

    public static Guid UserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty
            ? id
            : throw new AccountException(AccountError.Unauthorized);
}
