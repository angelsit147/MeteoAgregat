using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Profiles;
using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Identity;

// Реєстрація облікових сервісів узгоджує Identity, SQL-сеанси та фонове надсилання листів.
public static class AccountDependencyInjection
{
    public static IServiceCollection AddAccounts(this IServiceCollection services)
    {
        services.AddDataProtection().SetApplicationName("MeteoAgregat");
        services
            .AddOptions<AccountOptions>()
            .BindConfiguration("Accounts")
            .Validate(AccountOptions.Valid, "Некоректні Accounts options.")
            .ValidateOnStart();
        services
            .AddOptions<EmailOptions>()
            .BindConfiguration("Email")
            .Validate(EmailOptions.Valid, "Перевірте email-конфігурацію; секрети не показуються.")
            .ValidateOnStart();
        services
            .AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = AccountValidation.MinPasswordLength;
                o.Lockout.AllowedForNewUsers = true;
                o.Tokens.PasswordResetTokenProvider = TokenOptions.DefaultProvider;
            })
            .AddEntityFrameworkStores<MeteoDbContext>()
            .AddDefaultTokenProviders();
        // Вбудовані валідатори замінюються єдиною узгодженою перевіркою Unicode-паролів.
        services.RemoveAll<IPasswordValidator<ApplicationUser>>();
        services.AddScoped<IPasswordValidator<ApplicationUser>, UnicodePasswordValidator>();
        services
            .AddOptions<IdentityOptions>()
            .Validate(
                o =>
                {
                    var p = o.Password;
                    return p.RequiredLength is >= 0 and <= AccountValidation.MaxPasswordLength
                        && p.RequiredUniqueChars is >= 0 and <= AccountValidation.MaxPasswordLength;
                },
                "Політика Identity має вкладатися в максимальну довжину пароля."
            )
            .ValidateOnStart();
        services
            // Строк токена Identity узгоджується з налаштованим строком відновлення пароля.
            .AddOptions<DataProtectionTokenProviderOptions>()
            .Configure<IOptions<AccountOptions>>(
                (o, settings) => o.TokenLifespan = TimeSpan.FromMinutes(settings.Value.ResetMinutes)
            );
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<IFavoriteService, FavoriteService>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<ResetEmailQueue>();
        services.AddHostedService<ResetEmailWorker>();
        services.AddSingleton<SqlTicketStore>();
        services.AddHostedService<AccountCleanupService>();
        return services;
    }
}
