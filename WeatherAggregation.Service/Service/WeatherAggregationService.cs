using Weather_Agg.Services.Model.Data;

namespace Weather_Agg.Services.Service;

public class WeatherAggregationService : IWeatherAggregationService
{
    public async Task<IEnumerable<WeatherStationAggregation>> UpdateTemperatures(IEnumerable<WeatherStation> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);

        return await Task.FromResult(stations.GroupBy(station => station.stationName)
            .Select(station => new WeatherStationAggregation
            {
                stationName = station.Key.ToLower(),
                min = station.Min(s => s.temperature),
                mean = station.Average(s => s.temperature),
                max = station.Max(s => s.temperature)
            })
            .ToList());
    }
}
