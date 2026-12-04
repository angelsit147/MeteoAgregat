using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.UnitTests;

public sealed class UnicodePasswordTests
{
    private static UserManager<ApplicationUser> Manager(MeteoDbContext db, PasswordOptions? password = null) =>
        new(
            new UserStore<ApplicationUser, IdentityRole<Guid>, MeteoDbContext, Guid>(db),
            Options.Create(new IdentityOptions { Password = password ?? new() }),
            new PasswordHasher<ApplicationUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<ApplicationUser>>.Instance
        );

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public async Task UnicodeCategoriesAndBoundsMatchPolicy(int scenario)
    {
        (string Value, bool Valid)[] cases =
        [
            ("Abcdef1!", true),
            ("Абвгде1!", true),
            ("ІїЄєҐґ1!", true),
            ("ЇїАаBc1!", true),
            ("Абвгде12", false),
            ("абвгде1!", false),
            ("АБВГДЕ1!", false),
            ("Абвгде!!", false),
            ("Абвгде1 ", true),
            ("𐐀𐐨abcd1!", true),
            ("Abcdef1😀", true),
            ("Abcdef1̈", false),
            ("Aa1!", false),
            ("Aa1!" + new string('x', 124), true),
            ("Aa1!" + new string('x', 125), false),
        ];
        using var db = new MeteoDbContext(
            new DbContextOptionsBuilder<MeteoDbContext>()
                .UseSqlServer(
                    "Server=127.0.0.1,1;Database=Unused;Integrated Security=True;Connect Timeout=1;Encrypt=True"
                )
                .Options
        );
        using var manager = Manager(db);
        var result = await new UnicodePasswordValidator(new()).ValidateAsync(manager, new(), cases[scenario].Value);
        Assert.Equal(cases[scenario].Valid, result.Succeeded);
    }

    [Fact]
    public async Task StandardAsciiValidatorAndUnicodeExtensionHaveIntentionalDifference()
    {
        using var db = new MeteoDbContext(new DbContextOptionsBuilder<MeteoDbContext>().Options);
        using var manager = Manager(db);
        var value = "ІїЄєҐґ1!";
        Assert.False((await new PasswordValidator<ApplicationUser>().ValidateAsync(manager, new(), value)).Succeeded);
        Assert.True((await new UnicodePasswordValidator(new()).ValidateAsync(manager, new(), value)).Succeeded);
    }

    [Fact]
    public async Task UniqueAndMalformedUtf16ChecksRemainEnforced()
    {
        using var db = new MeteoDbContext(new DbContextOptionsBuilder<MeteoDbContext>().Options);
        using var manager = Manager(db, new()
        {
            RequiredUniqueChars = 8
        });
        var validator = new UnicodePasswordValidator(new());
        Assert.False((await validator.ValidateAsync(manager, new(), "Аа1!Аа1!")).Succeeded);
        Assert.True((await validator.ValidateAsync(manager, new(), "ІїЄєҐґ1!")).Succeeded);
        Assert.False((await validator.ValidateAsync(manager, new(), "Аа1!abcd" + (char)0xD800)).Succeeded);
    }
}
