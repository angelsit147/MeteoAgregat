using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Identity;

namespace MeteoAgregat.UnitTests;

public sealed class AccountValidationTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("x\u0001y")]
    public void InvalidNamesAreRejected(string? value) =>
        Assert.Throws<AccountException>(() => AccountValidation.Name(value));

    [Fact]
    public void NamesNormalizeWhitespaceAndPreserveUnicode()
    {
        Assert.Equal("Ангеліна Сітайло", AccountValidation.Name("  Ангеліна   Сітайло  "));
        Assert.Throws<AccountException>(() => AccountValidation.Name(new('x', 81)));
    }

    [Theory]
    [InlineData("bad")]
    [InlineData("x@localhost")]
    [InlineData("x y@example.invalid")]
    [InlineData("Somebody <x@example.invalid>")]
    public void InvalidEmailIsRejected(string value) =>
        Assert.Throws<AccountException>(() => AccountValidation.Email(value));

    [Theory]
    [InlineData(7)]
    [InlineData(129)]
    [InlineData(0)]
    public void PasswordLengthIsBounded(int length) =>
        Assert.Throws<AccountException>(() => AccountValidation.Password(new('x', length), new('x', length)));

    [Fact]
    public void PasswordConfirmationAndMaximumNameEmailAreValidated()
    {
        Assert.Throws<AccountException>(() => AccountValidation.Password("Fixture!Pass42", "different"));
        Assert.Throws<AccountException>(() => AccountValidation.Email(new('x', 255)));
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("https://localhost/other")]
    [InlineData("https://localhost?x=y")]
    [InlineData("https://user:password@localhost")]
    [InlineData("https://localhost/#fragment")]
    public void ResetOriginCannotBeUntrustedPathCredentialsOrHttp(string origin) =>
        Assert.False(AccountOptions.Valid(new()
        {
            ResetOrigin = origin
        }));

    [Fact]
    public void OptionsHaveSafeDefaultsAndRejectUnsafeLimits()
    {
        Assert.True(AccountOptions.Valid(new()));
        Assert.False(AccountOptions.Valid(new()
        {
            IdleMinutes = 0
        }));
        Assert.False(AccountOptions.Valid(new()
        {
            AbsoluteHours = 25
        }));
        Assert.False(AccountOptions.Valid(new()
        {
            ResetMinutes = 31
        }));
        Assert.True(EmailOptions.Valid(new()));
        Assert.False(EmailOptions.Valid(new()
        {
            TlsMode = "None"
        }));
        Assert.False(EmailOptions.Valid(new()
        {
            Enabled = true
        }));
    }

    [Fact]
    public void RememberedDefaultsStayBoundedWithoutChangingOrdinaryLimits()
    {
        var options = new AccountOptions();
        Assert.Equal(TimeSpan.FromMinutes(30), options.IdleLimit(false));
        Assert.Equal(TimeSpan.FromHours(12), options.AbsoluteLimit(false));
        Assert.Equal(TimeSpan.FromDays(14), options.IdleLimit(true));
        Assert.Equal(TimeSpan.FromDays(30), options.AbsoluteLimit(true));
        Assert.True(AccountOptions.Valid(options));
        options.RememberAbsoluteDays = 31;
        Assert.False(AccountOptions.Valid(options));
        options.RememberAbsoluteDays = 30;
        options.RememberIdleHours = 721;
        Assert.False(AccountOptions.Valid(options));
    }

    [Fact]
    public void ResetDeliveryQueueIsBoundedAndDoesNotPretendSmtpWasSent()
    {
        var queue = new ResetEmailQueue();
        var job = new ResetDelivery(
            "fixture@example.invalid",
            new Uri("https://example.invalid/reset-password.html?token=fixture"),
            DateTimeOffset.UtcNow.AddMinutes(30)
        );
        for (var i = 0; i < 16; i++)
            Assert.True(queue.TryPublish(job));
        Assert.False(queue.TryPublish(job));
    }

    [Fact]
    public void EnabledSmtpRequiresTlsSenderAndCredentials()
    {
        var o = new EmailOptions
        {
            Enabled = true,
            Host = "smtp.example.invalid",
            Sender = "fixture@example.invalid",
        };
        Assert.False(EmailOptions.Valid(o));
        o.Username = "fixture";
        o.Password = "fixture-only";
        Assert.True(EmailOptions.Valid(o));
        o.TlsMode = "SslOnConnect";
        Assert.True(EmailOptions.Valid(o));
        o.TlsMode = "None";
        Assert.False(EmailOptions.Valid(o));
    }
}
