using System.Text;
using Weather_Agg.Services.Model.Data;

namespace Weather_Agg.Services.Service;

public class WeatherAggregationService : IWeatherAggregationService
{
    public async Task<IEnumerable<WeatherStationAggregation>> UpdateTemperatures(IEnumerable<WeatherStation> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);

        return await Task.FromResult(stations
                        .GroupBy(station => NormalizeStationName(station.stationName), StringComparer.Ordinal)
                        .Select(station => new WeatherStationAggregation
                        {
                            stationName = station.Key,
                            min = station.Min(s => s.temperature),
                            mean = station.Average(s => s.temperature),
                            max = station.Max(s => s.temperature)
                        })
                        .ToList());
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
}
