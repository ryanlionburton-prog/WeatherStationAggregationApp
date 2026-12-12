using System.ComponentModel.DataAnnotations;
using Weather_Agg.Services.Model.Validation;

namespace Weather_Agg.Services.Model.Data;

public class WeatherStation
{
    [Required]
    [ValidUtf8]
    public string stationName { get; set; } = string.Empty;

    [ValidTemperature]
    public double temperature { get; set; }
}