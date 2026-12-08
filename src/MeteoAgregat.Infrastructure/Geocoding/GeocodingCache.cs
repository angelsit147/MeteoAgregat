using MeteoAgregat.Core.Locations;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Geocoding;

// Короткочасний кеш підказок обмежений строком і місткістю в межах одного процесу.
public sealed class GeocodingCache(TimeProvider clock, IOptions<GeocodingOptions> options)
{
    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    private sealed record Entry(IReadOnlyList<LocationCandidate> Values, DateTimeOffset ExpiresAt);

    public bool TryGet(string key, out IReadOnlyList<LocationCandidate> values)
    {
        lock (gate)
        {
            if (entries.TryGetValue(key, out var entry) && clock.GetUtcNow() < entry.ExpiresAt)
            {
                values = entry.Values;
                return true;
            }

            entries.Remove(key);
            values = [];
            return false;
        }
    }

    public void Set(string key, IReadOnlyList<LocationCandidate> values)
    {
        lock (gate)
        {
            // Перед додаванням видаляються прострочені записи та перевіряється місткість кешу.
            var now = clock.GetUtcNow();
            foreach (
                var expired in entries.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray()
            )
                entries.Remove(expired);
            if (!entries.ContainsKey(key) && entries.Count >= options.Value.CacheCapacity)
                entries.Remove(entries.First().Key);
            entries[key] = new(values.ToArray(), now.AddSeconds(options.Value.CacheSeconds));
        }
    }
}
