using Microsoft.AspNetCore.Identity;

namespace MeteoAgregat.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser() => Id = Guid.NewGuid();

    public string DisplayName { get; set; } = string.Empty;
    public string TermsVersion { get; set; } = string.Empty;
    public DateTimeOffset TermsAcceptedAtUtc
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
