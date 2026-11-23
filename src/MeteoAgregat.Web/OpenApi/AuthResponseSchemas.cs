namespace MeteoAgregat.Web.OpenApi;

public sealed record PasswordPolicyResponse(
    int MinimumLength,
    int MaximumLength,
    bool RequireUppercase,
    bool RequireLowercase,
    bool RequireDigit,
    bool RequireNonAlphanumeric,
    int RequiredUniqueCharacters
);

public sealed record AuthCsrfResponse(
    string RequestToken,
    string HeaderName,
    string TermsVersion,
    PasswordPolicyResponse PasswordPolicy,
    int FavoriteLimit
);

public sealed record RegisterResponse(Guid UserId);

public sealed record LoginResponse(bool Authenticated);

public sealed record ForgotPasswordResponse(string Message);
