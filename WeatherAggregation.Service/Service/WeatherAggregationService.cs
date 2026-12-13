using System.ComponentModel.DataAnnotations;
using System.Text;
using Weather_Agg.Services.Model.Data;

namespace Weather_Agg.Services.Service;

public class WeatherAggregationService : IWeatherAggregationService
{
    private const long ProgressLogInterval = 1_000_000;

    public Task<IEnumerable<WeatherStationAggregation>> UpdateTemperatures(IEnumerable<WeatherStation> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);

        IEnumerable<WeatherStationAggregation> result = stations
            .GroupBy(station => NormalizeStationName(station.stationName))
            .Select(station => new WeatherStationAggregation
            {
                stationName = station.Key,
                min = station.Min(value => value.temperature),
                mean = station.Average(value => value.temperature),
                max = station.Max(value => value.temperature)
            })
            .ToList();

        return Task.FromResult(result);
    }

    public async Task<WeatherAggregationResult> UpdateTemperatures(
        IAsyncEnumerable<WeatherStation?> stations,
        Action<long>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stations);

        var aggregates = new Dictionary<string, StationAggregate>(StringComparer.Ordinal);
        long recordCount = 0;

        await foreach (var station in stations.WithCancellation(cancellationToken))
        {
            recordCount++;
            if (station is null)
            {
                throw new InvalidDataException($"Measurement {recordCount} must not be null.");
            }

            var validationResults = new List<ValidationResult>();
            if (!Validator.TryValidateObject(
                station,
                new ValidationContext(station),
                validationResults,
                validateAllProperties: true))
            {
                var errors = string.Join("; ", validationResults.Select(result => result.ErrorMessage));
                throw new InvalidDataException($"Measurement {recordCount} is invalid: {errors}");
            }

            var normalizedStationName = NormalizeStationName(station.stationName);
            if (aggregates.TryGetValue(normalizedStationName, out var aggregate))
            {
                aggregate.Add(station.temperature);
            }
            else
            {
                aggregates.Add(normalizedStationName, new StationAggregate(station.temperature));
            }

            if (recordCount % ProgressLogInterval == 0)
            {
                progress?.Invoke(recordCount);
            }
        }

        if (recordCount == 0)
        {
            throw new InvalidDataException("The NDJSON upload must contain at least one measurement.");
        }

        var results = aggregates.Select(pair => new WeatherStationAggregation
        {
            stationName = pair.Key,
            min = pair.Value.Minimum,
            mean = pair.Value.Sum / pair.Value.Count,
            max = pair.Value.Maximum
        }).ToArray();

        return new WeatherAggregationResult(recordCount, results);
    }

    private static string NormalizeStationName(string stationName)
    {
        var normalized = new StringBuilder(stationName.Length);
        var startOfWord = true;

        foreach (var rune in stationName.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                normalized.Append(rune);
                startOfWord = true;
            }
            else if (Rune.IsLetter(rune))
            {
                normalized.Append(startOfWord ? Rune.ToUpperInvariant(rune) : Rune.ToLowerInvariant(rune));
                startOfWord = false;
            }
            else
            {
                normalized.Append(rune);
            }
        }

        return normalized.ToString();
    }

    private sealed class StationAggregate(double temperature)
    {
        public double Minimum { get; private set; } = temperature;
        public double Maximum { get; private set; } = temperature;
        public double Sum { get; private set; } = temperature;
        public long Count { get; private set; } = 1;

        public void Add(double temperature)
        {
            Minimum = Math.Min(Minimum, temperature);
            Maximum = Math.Max(Maximum, temperature);
            Sum += temperature;
            Count++;
        }
    }
}
