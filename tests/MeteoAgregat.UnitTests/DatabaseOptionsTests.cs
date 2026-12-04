using MeteoAgregat.Infrastructure.Configuration;

namespace MeteoAgregat.UnitTests;

public sealed class DatabaseOptionsTests
{
    private readonly DatabaseOptionsValidator validator = new();

    [Fact]
    public void MissingDatabaseConfigurationAllowsLivenessWithoutPretendingToBeReady() =>
        Assert.True(validator.Validate(null, new()).Succeeded);

    [Theory]
    [InlineData(0, 3)]
    [InlineData(31, 3)]
    [InlineData(5, 0)]
    [InlineData(5, 11)]
    public void UnboundedOrZeroTimeoutsAreRejected(int command, int health) =>
        Assert.True(
            validator.Validate(null, new()
            {
                CommandTimeoutSeconds = command,
                HealthTimeoutSeconds = health
            }).Failed
        );

    [Fact]
    public void MalformedConnectionDoesNotEchoSensitiveValue()
    {
        const string canary = "sensitive-canary";
        var result = validator.Validate(null, new()
        {
            ConnectionString = $"Password={canary};UnknownOption=true"
        });
        Assert.True(result.Failed);
        Assert.DoesNotContain(canary, result.FailureMessage);
    }

    [Fact]
    public void MissingDatabaseNameIsRejected() =>
        Assert.True(
            validator.Validate(null, new()
            {
                ConnectionString = "Server=localhost;Integrated Security=true"
            }).Failed
        );
}
