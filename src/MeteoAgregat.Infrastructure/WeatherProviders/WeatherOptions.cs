using System.Net.Mail;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

public sealed class WeatherHttpOptions
{
    public int TimeoutSeconds { get; set; } = 7;
    public int MaxResponseBytes { get; set; } = 2097152;
    public int MaxPoints { get; set; } = 512;
    public int MaxPendingRequests { get; set; } = 16;
    public int OpenMeteoIntervalMs { get; set; } = 1000;
    public int OpenWeatherIntervalMs { get; set; } = 1100;
    public int MetNorwayIntervalMs { get; set; } = 250;
    public int WeatherApiIntervalMs { get; set; } = 1100;
    public int BackoffSeconds { get; set; } = 30;
    public int BackoffJitterMs { get; set; } = 250;
}

public sealed class OpenMeteoOptions
{
    public bool Enabled { get; set; } = true;
}

public sealed class OpenWeatherOptions
{
    public bool Enabled { get; set; } = true;
    public string? ApiKey
    {
        get; set;
    }
}

public sealed class WeatherApiOptions
{
    public bool Enabled { get; set; } = true;
    public string? ApiKey
    {
        get; set;
    }
    public int ForecastDays { get; set; } = 3;
}

public sealed class MetNorwayOptions
{
    private static readonly string[] ReservedDomainSuffixes =
    [
        ".example",
        ".invalid",
        ".test",
        ".localhost",
        ".example.com",
        ".example.org",
        ".example.net",
    ];

    public bool Enabled { get; set; } = true;
    public string? UserAgent
    {
        get; set;
    }

    public string? GetHeaderValue()
    {
        var value = UserAgent?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        var separator = value.IndexOf(' ');
        if (separator < 0)
            return value;
        var contact = value[(separator + 1)..].Trim();
        return contact.StartsWith('(') ? value : $"{value[..separator]} ({contact})";
    }

    // Ідентифікація MET перевіряє контакт і відхиляє зарезервовані демонстраційні домени.
    public bool HasValidIdentification()
    {
        var header = GetHeaderValue();
        if (header is null)
            return true;
        if (header.Length > 512 || header.Any(char.IsControl))
            return false;
        using var request = new HttpRequestMessage();
        if (!request.Headers.UserAgent.TryParseAdd(header))
            return false;
        var open = header.IndexOf('(');
        if (open <= 0 || !header.EndsWith(')'))
            return false;
        var contact = header[(open + 1)..^1].Trim();
        string? domain = null;
        if (MailAddress.TryCreate(contact, out var email) && email.Address == contact && email.DisplayName.Length == 0)
            domain = email.Host;
        else if (
            Uri.TryCreate(contact, UriKind.Absolute, out var url)
            && url.Scheme == "https"
            && url.UserInfo.Length == 0
            && !url.IsLoopback
            && url.HostNameType == UriHostNameType.Dns
        )
            domain = url.DnsSafeHost;
        if (domain is null || !domain.Contains('.'))
            return false;
        domain = domain.ToLowerInvariant();
        return domain is not ("example.com" or "example.org" or "example.net")
            && !ReservedDomainSuffixes.Any(domain.EndsWith);
    }
}

public sealed class MetCacheOptions
{
    public int MaxEntries { get; set; } = 128;
    public int InactiveDays { get; set; } = 30;

    // Мінімальна пауза MET відокремлена від строку актуальності збереженого тіла відповіді.
    public int MinimumRequestIntervalMinutes { get; set; } = 180;
}
