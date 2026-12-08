using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Persistence;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Identity;

// Облікові операції поєднують Identity з транзакційним станом сеансів і відновлення.
public sealed class AccountService(
    MeteoDbContext db,
    UserManager<ApplicationUser> users,
    IUserClaimsPrincipalFactory<ApplicationUser> principals,
    ResetEmailQueue email,
    TimeProvider clock,
    IOptions<AccountOptions> options,
    ILogger<AccountService> logger
) : IAccountService
{
    private static readonly ApplicationUser Dummy = new();
    private static readonly PasswordHasher<ApplicationUser> DummyHasher = new();
    private static readonly string DummyHash = DummyHasher.HashPassword(
        Dummy,
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    );

    // Реєстрація перевіряє дані й версію умов та створює користувача разом із налаштуваннями.
    public async Task<Guid> RegisterAsync(RegisterRequest request, CancellationToken token)
    {
        var name = AccountValidation.Name(request.DisplayName);
        var address = AccountValidation.Email(request.Email);
        AccountValidation.Password(request.Password, request.ConfirmPassword);
        if (!request.AcceptedTerms || request.TermsVersion != options.Value.TermsVersion)
            throw new AccountException(AccountError.Validation);
        try
        {
            return await AccountDatabase.Guard(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
                // Блокування адреси й транзакція узгоджують конкурентну реєстрацію користувачів.
                if (await AccountDatabase.LockEmail(db, users.NormalizeEmail(address), token) is not null)
                    throw new AccountException(AccountError.DuplicateEmail);
                var user = new ApplicationUser
                {
                    Email = address,
                    DisplayName = name,
                    TermsVersion = options.Value.TermsVersion,
                    TermsAcceptedAtUtc = clock.GetUtcNow(),
                    CreatedAtUtc = clock.GetUtcNow(),
                    LockoutEnabled = true,
                };
                user.UserName = user.Id.ToString("N");
                var created = await users.CreateAsync(user, request.Password);
                if (!created.Succeeded)
                    throw new AccountException(
                        created.Errors.Any(e => e.Code == "DuplicateEmail")
                            ? AccountError.DuplicateEmail
                            : AccountError.Validation
                    );
                db.UserSettings.Add(new()
                {
                    UserId = user.Id,
                    TemperatureUnit = TemperatureUnit.C
                });
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
                return user.Id;
            });
        }
        catch (AccountException e) when (e.Error == AccountError.Conflict)
        {
            throw new AccountException(AccountError.DuplicateEmail);
        }
    }

    // Вхід перевіряє пароль і блокування та формує серверну ідентичність користувача.
    public Task<ClaimsPrincipal> LoginAsync(LoginRequest request, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            var address = AccountValidation.Email(request.Email);
            if (request.Password is null || request.Password.Length is < 1 or > 128)
                throw new AccountException(AccountError.InvalidCredentials);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockEmail(db, users.NormalizeEmail(address), token);
            var now = clock.GetUtcNow();
            if (user is null)
            {
                // Перевірка хешу зменшує відмінність обробки наявної та відсутньої адреси.
                _ = DummyHasher.VerifyHashedPassword(Dummy, DummyHash, request.Password);
                throw new AccountException(AccountError.InvalidCredentials);
            }

            if (user.LockoutEnd > now)
                throw new AccountException(AccountError.InvalidCredentials);
            if (!await users.CheckPasswordAsync(user, request.Password))
            {
                // Невдалі спроби входу накопичуються для тимчасового блокування облікового запису.
                user.AccessFailedCount++;
                if (user.AccessFailedCount >= options.Value.LockoutAttempts)
                {
                    user.LockoutEnd = now.AddMinutes(options.Value.LockoutMinutes);
                    user.AccessFailedCount = 0;
                }

                if (!(await users.UpdateAsync(user)).Succeeded)
                    throw new AccountException(AccountError.InvalidCredentials);
                await tx.CommitAsync(token);
                throw new AccountException(AccountError.InvalidCredentials);
            }

            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            if (!(await users.UpdateAsync(user)).Succeeded)
                throw new AccountException(AccountError.InvalidCredentials);
            var principal = await principals.CreateAsync(user);
            await tx.CommitAsync(token);
            return principal;
        });

    public Task<AccountView> MeAsync(Guid userId, CancellationToken token) =>
        AccountDatabase.Guard(async () =>
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, token)
                ?? throw new AccountException(AccountError.Unauthorized);
            var settings = await db.UserSettings.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, token)
                ?? throw new AccountException(AccountError.StorageUnavailable);
            return new AccountView(
                user.Id,
                user.DisplayName,
                user.Email!,
                settings.TemperatureUnit,
                settings.DefaultLocationId
            );
        });

    // Запит відновлення готує одноразовий стан і передає лист до обмеженої фонової черги.
    public async Task ForgotAsync(ForgotPasswordRequest request, CancellationToken token)
    {
        var address = AccountValidation.Email(request.Email);
        var link = await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockEmail(db, users.NormalizeEmail(address), token);
            if (user is null)
                return null;
            var now = clock.GetUtcNow();

            // Повторне надсилання обмежується за часом, а попередні стани відновлення замінюються.
            var pending = await db.PasswordResetStates.Where(x => x.UserId == user.Id).ToArrayAsync(token);
            if (
                pending.Any(x =>
                    x.CreatedAtUtc <= now && x.CreatedAtUtc > now.AddMinutes(-1) && x.ConsumedAtUtc == null
                )
            )
                return null;
            db.PasswordResetStates.RemoveRange(pending);
            var raw = await users.GeneratePasswordResetTokenAsync(user);
            var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(raw));
            db.PasswordResetStates.Add(
                new()
                {
                    UserId = user.Id,
                    // У базі зберігається дайджест токена відновлення замість його відкритого значення.
                    TokenDigest = Digest(user.Id, encoded),
                    CreatedAtUtc = now,
                    ExpiresAtUtc = now.AddMinutes(options.Value.ResetMinutes),
                }
            );
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return new Uri(
                options.Value.ResetOrigin.TrimEnd('/')
                    + "/reset-password.html?email="
                    + Uri.EscapeDataString(user.Email!)
                    + "&token="
                    + encoded
            );
        });
        if (link is null)
            return;
        if (!email.TryPublish(new(address, link, clock.GetUtcNow().AddMinutes(options.Value.ResetMinutes))))
            logger.LogWarning("Password reset delivery queue is full; request remains generic.");
    }

    // Відновлення змінює пароль за чинним токеном і відкликає попередні сеанси.
    public async Task ResetAsync(ResetPasswordRequest request, CancellationToken token)
    {
        var address = AccountValidation.Email(request.Email);
        AccountValidation.Password(request.NewPassword, request.ConfirmPassword);
        if (
            request.Token is null
            || request.Token.Length is < 16 or > 4096
            || request.Token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')
        )
            throw new AccountException(AccountError.ResetInvalid);
        await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockEmail(db, users.NormalizeEmail(address), token)
                ?? throw new AccountException(AccountError.ResetInvalid);
            var now = clock.GetUtcNow();
            var digest = Digest(user.Id, request.Token);
            // Одноразове використання токена фіксується в тій самій транзакції, що й зміна пароля.
            var claimed = await db
                .PasswordResetStates.Where(x =>
                    x.TokenDigest == digest
                    && x.UserId == user.Id
                    && x.CreatedAtUtc <= now
                    && x.ExpiresAtUtc > now
                    && x.ConsumedAtUtc == null
                )
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAtUtc, now), token);
            if (claimed != 1)
                throw new AccountException(AccountError.ResetInvalid);
            string raw;
            try
            {
                raw = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
            }
            catch (FormatException)
            {
                throw new AccountException(AccountError.ResetInvalid);
            }

            var result = await users.ResetPasswordAsync(user, raw, request.NewPassword);
            if (!result.Succeeded)
                throw new AccountException(
                    result.Errors.Any(e => e.Code == "InvalidToken")
                        ? AccountError.ResetInvalid
                        : AccountError.Validation
                );
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            await db.AuthTickets.Where(x => x.UserId == user.Id).ExecuteDeleteAsync(token);
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return true;
        });
    }

    // Зміна пароля потребує чинної автентифікації, поточного пароля та нових облікових даних.
    public async Task ChangePasswordAsync(
        ClaimsPrincipal principal,
        ChangePasswordRequest request,
        CancellationToken token
    )
    {
        AccountValidation.Password(request.NewPassword, request.ConfirmPassword);
        if (
            request.CurrentPassword is null
            || request.CurrentPassword.Length is < 1 or > AccountValidation.MaxPasswordLength
        )
            throw new AccountException(AccountError.Validation);
        var userId = SqlTicketStore.UserId(principal);
        await AccountDatabase.Guard(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var user = await AccountDatabase.LockUser(db, userId, token);
            if (user is null || user.SecurityStamp != principal.FindFirstValue("AspNet.Identity.SecurityStamp"))
                throw new AccountException(AccountError.Unauthorized);
            var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
                throw new AccountException(
                    result.Errors.Any(e => e.Code == "PasswordMismatch")
                        ? AccountError.IncorrectCurrentPassword
                        : AccountError.Validation
                );
            await db.AuthTickets.Where(x => x.UserId == userId).ExecuteDeleteAsync(token);
            // Зміна пароля відкликає попередні сеанси та запити відновлення.
            await db.PasswordResetStates.Where(x => x.UserId == userId).ExecuteDeleteAsync(token);
            await tx.CommitAsync(token);
            return true;
        });
    }

    internal static string Digest(Guid userId, string encoded) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId.ToString("N") + "|" + encoded)));
}
