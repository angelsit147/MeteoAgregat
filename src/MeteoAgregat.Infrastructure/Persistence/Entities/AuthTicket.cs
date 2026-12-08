namespace MeteoAgregat.Infrastructure.Persistence.Entities;

// Збережений сеанс містить хеш ключа, захищений квиток і незалежні часові межі.
public sealed class AuthTicket
{
    public string KeyHash { get; set; } = string.Empty;
    public Guid UserId
    {
        get; set;
    }
    public byte[] ProtectedTicket { get; set; } = [];
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset LastActivityAtUtc
    {
        get; set;
    }
    public DateTimeOffset AbsoluteExpiresAtUtc
    {
        get; set;
    }
    public bool IsPersistent
    {
        get; set;
    }
    public byte[] RowVersion { get; set; } = [];
}

// Стан одноразового відновлення зберігає дайджест токена та час його споживання.
public sealed class PasswordResetState
{
    public string TokenDigest { get; set; } = string.Empty;
    public Guid UserId
    {
        get; set;
    }
    public DateTimeOffset ExpiresAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ConsumedAtUtc
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public byte[] RowVersion { get; set; } = [];
}
