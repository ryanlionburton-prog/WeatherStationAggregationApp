using Weather_Agg.Services.Model.Data;

namespace Weather_Agg.Services.Service;

public sealed record WeatherAggregationResult(
    long RecordCount,
    IReadOnlyList<WeatherStationAggregation> Aggregations);
