using MeteoAgregat.Core.Accounts;

namespace MeteoAgregat.Infrastructure.Identity;

// Налаштування узгоджують строки сеансів, відновлення та обмеження облікових операцій.
public sealed class AccountOptions
{
    public string TermsVersion { get; set; } = "v2";
    public int IdleMinutes { get; set; } = 30;
    public int AbsoluteHours { get; set; } = 12;
    public int RememberIdleHours { get; set; } = 336;
    public int RememberAbsoluteDays { get; set; } = 30;
    public int ChangePasswordPerMinute { get; set; } = 5;
    public int ResetMinutes { get; set; } = 30;
    public int LockoutAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int RegisterPerMinute { get; set; } = 5;
    public int LoginPerMinute { get; set; } = 10;
    public int ForgotPerMinute { get; set; } = 3;
    public int ResetPerMinute { get; set; } = 5;
    public int ActivityPerMinute { get; set; } = 30;
    public int DeletePerMinute { get; set; } = 3;
    public string ResetOrigin { get; set; } = "https://localhost:7243";

    public TimeSpan IdleLimit(bool persistent) =>
        persistent ? TimeSpan.FromHours(RememberIdleHours) : TimeSpan.FromMinutes(IdleMinutes);

    public TimeSpan AbsoluteLimit(bool persistent) =>
        persistent ? TimeSpan.FromDays(RememberAbsoluteDays) : TimeSpan.FromHours(AbsoluteHours);

    // Часові ліміти й базове HTTPS-походження перевіряються перед використанням налаштувань.
    public static bool Valid(AccountOptions o) =>
        o.TermsVersion is { Length: >= 1 and <= 32 }
        && o.IdleMinutes is >= 1 and <= 120
        && o.AbsoluteHours is >= 1 and <= 24
        && o.IdleMinutes <= o.AbsoluteHours * 60
        && o.RememberAbsoluteDays is >= 1 and <= 30
        && o.RememberIdleHours >= 1
        && o.RememberIdleHours <= o.RememberAbsoluteDays * 24
        && o.ResetMinutes is >= 1 and <= 30
        && o.LockoutAttempts is >= 1 and <= 20
        && o.LockoutMinutes is >= 1 and <= 60
        && new[]
        {
            o.RegisterPerMinute,
            o.LoginPerMinute,
            o.ForgotPerMinute,
            o.ResetPerMinute,
            o.ActivityPerMinute,
            o.DeletePerMinute,
            o.ChangePasswordPerMinute,
        }.All(x => x is >= 1 and <= 120)
        && Uri.TryCreate(o.ResetOrigin, UriKind.Absolute, out var origin)
        && origin.Scheme == "https"
        && origin.UserInfo.Length == 0
        && origin.AbsolutePath == "/"
        && origin.Query.Length == 0
        && origin.Fragment.Length == 0;
}

public sealed class EmailOptions
{
    public bool Enabled
    {
        get; set;
    }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string TlsMode { get; set; } = "StartTls";
    public string Sender { get; set; } = "";
    public bool UseAuthentication { get; set; } = true;
    public string? Username
    {
        get; set;
    }
    public string? Password
    {
        get; set;
    }
    public int TimeoutSeconds { get; set; } = 10;

    // Активна пошта потребує SMTP-параметрів і облікових даних за ввімкненої автентифікації.
    public static bool Valid(EmailOptions o)
    {
        if (
            o.Port is < 1 or > 65535
            || o.TimeoutSeconds is < 1 or > 30
            || o.TlsMode is not ("StartTls" or "SslOnConnect")
        )
            return false;
        if (!o.Enabled)
            return true;
        try
        {
            return !string.IsNullOrWhiteSpace(o.Host)
                && AccountValidation.Email(o.Sender).Length > 0
                && (!o.UseAuthentication || !string.IsNullOrEmpty(o.Username) && !string.IsNullOrEmpty(o.Password));
        }
        catch (AccountException)
        {
            return false;
        }
    }
}
