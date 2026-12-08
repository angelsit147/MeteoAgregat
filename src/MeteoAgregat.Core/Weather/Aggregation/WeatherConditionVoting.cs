namespace MeteoAgregat.Core.Weather.Aggregation;

// Категорія погоди визначається голосуванням придатних джерел із вибором представника.
public sealed class WeatherConditionVoting(WeatherNormalizer normalizer)
{
    public ConditionConsensus Vote(IEnumerable<ConditionInput> inputs, double? consensusTemperature)
    {
        var groups = inputs.GroupBy(x => x.Provider).OrderBy(g => g.Key).ToArray();

        // Суперечливі категорії одного джерела не утворюють додаткових голосів.
        var usable = groups
            .Where(g => g.Select(x => (x.Condition, x.Quality)).Distinct().Count() == 1)
            .Select(g =>
            {
                var first = g.First();
                var temperatures = g.Select(x => x.TemperatureC).Distinct().ToArray();
                var days = g.Where(x => x.DayQuality == MetricQuality.Available && x.IsDay.HasValue)
                    .Select(x => x.IsDay)
                    .Distinct()
                    .ToArray();
                return first with
                {
                    TemperatureC = temperatures.Length == 1 ? temperatures[0] : null,
                    IsDay = days.Length == 1 ? days[0] : null,
                    DayQuality = days.Length == 1 ? MetricQuality.Available : MetricQuality.Missing,
                };
            })
            .Where(x =>
                x.Quality == MetricQuality.Available
                && x.Condition.HasValue
                && x.Condition != WeatherCondition.Unknown
                && Enum.IsDefined(x.Condition.Value)
            )
            .ToArray();
        var missing = groups.Select(g => g.Key).Except(usable.Select(x => x.Provider)).ToArray();
        if (usable.Length == 0)
            return new(null, null, null, [], missing, false, false);
        var counts = usable.GroupBy(x => x.Condition!.Value).ToDictionary(g => g.Key, g => g.Count());
        var max = counts.Values.Max();
        var tied = counts.Where(x => x.Value == max).Select(x => x.Key).ToHashSet();
        double Distance(ConditionInput input)
        {
            var temperature = normalizer.Normalize(input.TemperatureC, WeatherMetric.Temperature, "C").Value;
            return temperature.HasValue && consensusTemperature.HasValue
                ? Math.Abs(temperature.Value - consensusTemperature.Value)
                : double.PositiveInfinity;
        }

        // За рівності голосів діють близькість температури до медіани та порядок джерел.
        var selected = usable
            .Where(x => tied.Contains(x.Condition!.Value))
            .OrderBy(Distance)
            .ThenBy(x => x.Provider)
            .First();

        return new(
            selected.Condition,
            selected.DayQuality == MetricQuality.Available ? selected.IsDay : null,
            selected.Provider,
            usable.Select(x => x.Provider).ToArray(),
            missing,
            counts.Count > 1,
            tied.Count > 1
        );
    }
}
