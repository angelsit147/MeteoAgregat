using System.Globalization;
using System.Text;
using MeteoAgregat.Core.Accounts;
using Microsoft.AspNetCore.Identity;

namespace MeteoAgregat.Infrastructure.Identity;

// Пароль перевіряється за правилами Identity з підтримкою категорій літер Unicode.
public sealed class UnicodePasswordValidator(IdentityErrorDescriber errors) : IPasswordValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(
        UserManager<ApplicationUser> manager,
        ApplicationUser user,
        string? password
    )
    {
        ArgumentNullException.ThrowIfNull(manager);
        var options = manager.Options.Password;
        password ??= "";
        var failures = new List<IdentityError>();
        var upper = false;
        var lower = false;
        var digit = false;
        var special = false;
        // Категорії літер перевіряються за Unicode-кодами без нормалізації самого пароля.
        for (var offset = 0; offset < password.Length;)
        {
            if (!Rune.TryGetRuneAt(password, offset, out var rune))
            {
                failures.Add(
                    new()
                    {
                        Code = "PasswordInvalidUnicode",
                        Description = "Некоректна Unicode-послідовність."
                    }
                );
                break;
            }

            var category = Rune.GetUnicodeCategory(rune);
            upper |= category == UnicodeCategory.UppercaseLetter;
            lower |= category == UnicodeCategory.LowercaseLetter;
            digit |= rune.Value is >= '0' and <= '9';
            special |=
                category
                    is not (
                        UnicodeCategory.UppercaseLetter
                        or UnicodeCategory.LowercaseLetter
                        or UnicodeCategory.TitlecaseLetter
                        or UnicodeCategory.ModifierLetter
                        or UnicodeCategory.OtherLetter
                        or UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.SpacingCombiningMark
                        or UnicodeCategory.EnclosingMark
                        or UnicodeCategory.DecimalDigitNumber
                        or UnicodeCategory.LetterNumber
                        or UnicodeCategory.OtherNumber
                    );
            offset += rune.Utf16SequenceLength;
        }

        var minimum = Math.Max(AccountValidation.MinPasswordLength, options.RequiredLength);
        if (string.IsNullOrWhiteSpace(password) || password.Length < minimum)
            failures.Add(errors.PasswordTooShort(minimum));
        if (password.Length > AccountValidation.MaxPasswordLength)
            failures.Add(new()
            {
                Code = "PasswordTooLong",
                Description = "Перевищено максимальну довжину пароля."
            });
        if (options.RequireUppercase && !upper)
            failures.Add(errors.PasswordRequiresUpper());
        if (options.RequireLowercase && !lower)
            failures.Add(errors.PasswordRequiresLower());
        if (options.RequireDigit && !digit)
            failures.Add(errors.PasswordRequiresDigit());
        if (options.RequireNonAlphanumeric && !special)
            failures.Add(errors.PasswordRequiresNonAlphanumeric());
        if (password.Distinct().Count() < options.RequiredUniqueChars)
            failures.Add(errors.PasswordRequiresUniqueChars(options.RequiredUniqueChars));
        return Task.FromResult(
            failures.Count == 0 ? IdentityResult.Success : IdentityResult.Failed(failures.ToArray())
        );
    }
}
