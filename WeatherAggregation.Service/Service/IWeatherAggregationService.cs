using Weather_Agg.Services.Model.Data;

namespace Weather_Agg.Services.Service;

public interface IWeatherAggregationService
{
    Task<IEnumerable<WeatherStationAggregation>> UpdateTemperatures(IEnumerable<WeatherStation> stations);

    Task<WeatherAggregationResult> UpdateTemperatures(
        IAsyncEnumerable<WeatherStation?> stations,
        Action<long>? progress,
        CancellationToken cancellationToken);
}
