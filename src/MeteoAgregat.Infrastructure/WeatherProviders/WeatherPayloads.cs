using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeteoAgregat.Infrastructure.WeatherProviders;

public sealed record OpenMeteoPayload(
    JsonElement Latitude,
    JsonElement Longitude,
    JsonElement Timezone,
    JsonElement Hourly,
    [property: JsonPropertyName("hourly_units")] JsonElement HourlyUnits
)
{
    public JsonElement Daily
    {
        get; init;
    }

    [JsonPropertyName("daily_units")]
    public JsonElement DailyUnits
    {
        get; init;
    }

    [JsonPropertyName("utc_offset_seconds")]
    public JsonElement UtcOffsetSeconds
    {
        get; init;
    }
}

public sealed record OpenWeatherPayload(JsonElement Cod, JsonElement List, JsonElement City);

public sealed record MetNorwayPayload(JsonElement Type, JsonElement Geometry, JsonElement Properties);

// Доступ до JSON-полів зберігає відмінність між відсутністю та некоректним типом значення.
internal static class WeatherJson
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, MaxDepth = 32 };

    public static JsonElement Get(this JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var child) ? child : default;

    public static JsonElement At(this JsonElement value, int index) =>
        value.ValueKind == JsonValueKind.Array && index >= 0 && index < value.GetArrayLength() ? value[index] : default;

    public static string? Text(this JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static bool IsMissing(this JsonElement value) =>
        value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;

    public static bool TryNumber(this JsonElement value, out double number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number);
    }
}
