using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using MeteoAgregat.Core.Profiles;

namespace MeteoAgregat.Core.Accounts;

public enum AccountError
{
    Validation,
    DuplicateEmail,
    InvalidCredentials,
    Unauthorized,
    ResetInvalid,
    StorageUnavailable,
    Conflict,
    NotFound,
    FavoriteLimitReached,
    IncorrectCurrentPassword,
}

public sealed class AccountException(AccountError error) : Exception("Account operation failed.")
{
    public AccountError Error { get; } = error;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterRequest(
    string DisplayName,
    string Email,
    string Password,
    string ConfirmPassword,
    bool AcceptedTerms,
    string TermsVersion
);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword, string ConfirmPassword);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ForgotPasswordRequest(string Email);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword, string ConfirmPassword);

public sealed record AccountView(
    Guid UserId,
    string DisplayName,
    string Email,
    TemperatureUnit TemperatureUnit,
    Guid? DefaultLocationId
);

// Контракт операцій облікового запису відокремлює Core від Identity, HTTP і SQL.
public interface IAccountService
{
    Task<Guid> RegisterAsync(RegisterRequest request, CancellationToken token);
    Task<ClaimsPrincipal> LoginAsync(LoginRequest request, CancellationToken token);
    Task<AccountView> MeAsync(Guid userId, CancellationToken token);
    Task ForgotAsync(ForgotPasswordRequest request, CancellationToken token);
    Task ResetAsync(ResetPasswordRequest request, CancellationToken token);
    Task ChangePasswordAsync(ClaimsPrincipal principal, ChangePasswordRequest request, CancellationToken token);
}

public interface IEmailSender
{
    Task SendResetAsync(string recipient, Uri resetLink, CancellationToken token);
}

public sealed class EmailDeliveryException() : Exception("Email delivery unavailable.");

// Спільна валідація перевіряє формат облікових даних до виконання операцій.
public static class AccountValidation
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    // Ім’я нормалізується до NFC з усуненням повторних пробілів.
    public static string Name(string? name)
    {
        try
        {
            var normalized = string.Join(
                ' ',
                (name ?? "")
                    .Normalize(NormalizationForm.FormC)
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            );
            if (normalized.Length is < 1 or > 80 || normalized.Any(char.IsControl))
                throw new AccountException(AccountError.Validation);
            return normalized;
        }
        catch (ArgumentException)
        {
            throw new AccountException(AccountError.Validation);
        }
    }

    // Поштова адреса перевіряється без дозволу відображуваного імені та пробільних символів.
    public static string Email(string? value)
    {
        var email = value?.Trim() ?? "";
        if (
            email.Length is < 3 or > 254
            || email.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            || !MailAddress.TryCreate(email, out var address)
            || address.Address != email
            || address.DisplayName.Length != 0
            || !address.Host.Contains('.')
        )
            throw new AccountException(AccountError.Validation);
        return email;
    }

    // Перевіряються довжина й підтвердження пароля без зміни його символів.
    public static void Password(string? password, string? confirmation)
    {
        if (
            password is null
            || password.Length is < MinPasswordLength or > MaxPasswordLength
            || password != confirmation
        )
            throw new AccountException(AccountError.Validation);
    }
}
