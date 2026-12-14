using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace WeatherAggregation.Client.Model.Data;

public sealed class WeatherMeasurement
{
    [Required]
    [JsonPropertyName("stationName")]
    public string stationName { get; set; } = string.Empty;

    [Required]
    [JsonPropertyName("temperature")]
    public double temperature { get; set; }
}
