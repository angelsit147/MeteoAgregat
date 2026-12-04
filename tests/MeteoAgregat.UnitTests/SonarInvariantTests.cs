using System.Text.Json;
using MeteoAgregat.Core.Weather;
using MeteoAgregat.Infrastructure.Forecasting;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.UnitTests;

public sealed class SonarInvariantTests
{
    [Theory]
    [InlineData("temperature")]
    [InlineData("feelsLike")]
    [InlineData("minimum")]
    [InlineData("maximum")]
    [InlineData("canonical")]
    public void CacheRejectsOneUlpDifferenceInRedundantOrCanonicalValues(string field)
    {
        var packet = ForecastCacheTests.Packet();
        var policy = new ForecastCachePolicy(Options.Create(new ForecastCacheOptions()));
        var key = ForecastCacheTests.Keys().Create(
            packet.Location.Location.Coordinates, packet.Range.Zone.Id, ForecastCacheTests.Now
        );
        Assert.True(policy.IsValid(new(packet, policy.Expiry(packet)!.Value), key, ForecastCacheTests.Now));
        var model = packet.TodayModel[0];
        var days = packet.Days.ToArray();
        switch (field)
        {
            case "temperature":
                packet = packet with
                {
                    TodayModel = [model with { TemperatureC = Math.BitIncrement(model.TemperatureC) }]
                };
                break;
            case "feelsLike":
                packet = packet with
                {
                    TodayModel = [model with { FeelsLikeC = Math.BitIncrement(model.FeelsLikeC!.Value) }]
                };
                break;
            case "minimum":
                days[0] = days[0] with
                {
                    MinTemperatureC = Math.BitIncrement(days[0].MinTemperatureC!.Value)
                };
                packet = packet with
                {
                    Days = days
                };
                break;
            case "maximum":
                days[0] = days[0] with
                {
                    MaxTemperatureC = Math.BitIncrement(days[0].MaxTemperatureC!.Value)
                };
                packet = packet with
                {
                    Days = days
                };
                break;
            case "canonical":
                var metrics = model.Metrics.ToDictionary();
                var metric = metrics[WeatherMetric.Temperature];
                var value = Math.BitIncrement(model.TemperatureC);
                metrics[WeatherMetric.Temperature] = metric with
                {
                    Value = value
                };
                packet = packet with
                {
                    TodayModel = [model with { TemperatureC = value, Metrics = metrics }]
                };
                break;
        }

        Assert.False(policy.IsValid(new(packet, policy.Expiry(packet)!.Value), key, ForecastCacheTests.Now));
    }

    [Fact]
    public void ExtremaScopeRemainsInSerializedDayContract()
    {
        var day = ForecastCacheTests.Packet().Days[0];
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(day, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal("available3HourSlots", json.RootElement.GetProperty("temperatureExtremaScope").GetString());
    }
}
