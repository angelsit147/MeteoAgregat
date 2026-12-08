namespace MeteoAgregat.Infrastructure.Persistence.Entities;

// SQL-запис відповіді джерела зберігає HTTP-метадані окремо від агрегованого прогнозу.
public sealed class ProviderResponseCache
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProviderId { get; set; } = string.Empty;
    public string EndpointVersion { get; set; } = string.Empty;
    public string CoordinateKey { get; set; } = string.Empty;
    public string AltitudeKey { get; set; } = "none";
    public string? BodyJson
    {
        get; set;
    }
    public string BodySchemaVersion { get; set; } = string.Empty;
    public string? LastModifiedHeader
    {
        get; set;
    }
    public DateTimeOffset? HttpExpiresAtUtc
    {
        get; set;
    }
    public DateTimeOffset? FreshUntilUtc
    {
        get; set;
    }
    public DateTimeOffset? PayloadUpdatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? DownloadedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ValidatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ResponseDateAtUtc
    {
        get; set;
    }
    public int? ResponseAgeSeconds
    {
        get; set;
    }
    public DateTimeOffset? LastAccessedAtUtc
    {
        get; set;
    }
    public string? LastFailure
    {
        get; set;
    }
    public int? LastHttpStatusCode
    {
        get; set;
    }
    public bool RequestPending
    {
        get; set;
    }
    public DateTimeOffset? LastRequestAtUtc
    {
        get; set;
    }
    public DateTimeOffset NextAllowedRequestAtUtc
    {
        get; set;
    }
    public byte[] RowVersion { get; set; } = [];
}
