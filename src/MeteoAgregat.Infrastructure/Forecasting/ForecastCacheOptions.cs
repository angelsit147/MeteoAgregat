namespace MeteoAgregat.Infrastructure.Forecasting;

// Обмеження кешу задають строк, місткість, очищення та конкурентність оновлень.
public sealed class ForecastCacheOptions
{
    public bool Enabled { get; set; } = true;
    public int TtlMinutes { get; set; } = 60;
    public int MaxSnapshots { get; set; } = 512;
    public int CleanupBatchSize { get; set; } = 32;
    public int CleanupIntervalMinutes { get; set; } = 5;
    public int MaxConcurrentRefreshKeys { get; set; } = 8;
    public int FailureBackoffSeconds { get; set; } = 2;
    public int StoreTimeoutMilliseconds { get; set; } = 750;

    public string ProviderConfigRevision { get; set; } = "providers-v1";

    public static bool IsValid(ForecastCacheOptions o) =>
        o.TtlMinutes is >= 1 and <= 60
        && o.MaxSnapshots is >= 1 and <= 10000
        && o.CleanupBatchSize is >= 1 and <= 256
        && o.CleanupIntervalMinutes is >= 1 and <= 60
        && o.MaxConcurrentRefreshKeys is >= 1 and <= 100
        && o.FailureBackoffSeconds is >= 1 and <= 30
        && o.StoreTimeoutMilliseconds is >= 100 and <= 2000
        && o.ProviderConfigRevision is { Length: >= 1 and <= 32 }
        && o.ProviderConfigRevision.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
