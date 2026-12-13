using Microsoft.Extensions.Configuration;
using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using WeatherAggregation.Client.Configuration;

namespace WeatherAggregation.Client;

public class WeatherAggregationClient(
    IConfiguration configuration)
{
    private readonly string _stationsCount = ConfigurationOptions.StationCount;

    private readonly string _serviceUrl = ConfigurationOptions.ServiceUrl;

    private readonly string _apiKey = ConfigurationOptions.ApiKey;

    private readonly IConfiguration _configuration = configuration;


    public void RetreiveAndValidateConfiguration(ref int measurementCount, ref string endpoint, ref string apiKey)
    {
        var stationsCount = _configuration[_stationsCount + ":Value"];

        if (string.IsNullOrWhiteSpace(stationsCount))
        {
            Console.Error.WriteLine("No configuration found. Add Config Secrets as specified in the README.");
            return;
        }

        if (!int.TryParse(stationsCount, out measurementCount) || measurementCount <= 1)
        {
            Console.Error.WriteLine("The measurement count must be a positive integer.");
            return;
        }

        apiKey = _configuration[_apiKey + ":Value"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Console.Error.WriteLine("Provide an API key.");
            return;
        }

        endpoint = _configuration[_serviceUrl + ":Value"];

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            Console.Error.WriteLine("Provide a service URL.");
            Console.Error.WriteLine("The service URL is invalid.");
            return;
        }
    }

    public async Task<string> SendMeasurements(int measurementCount, string endpoint, string apiKey)
    {
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        try
        {
            ArgumentOutOfRangeException.ThrowIfNegative(measurementCount);

            using var client = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Add("X-API-Key", apiKey);
            
            List<WeatherMeasurement> contents = GenerateMeasurements(measurementCount);
            request.Content = JsonContent.Create(contents, options: jsonOptions);

            using var response = await client.SendAsync(request);

            var responseJson = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Request failed ({(int)response.StatusCode} {response.StatusCode}): {responseJson}");
                return "";
            }

            return responseJson;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Request failed: {ex.Message}");
            return "";
        }
    }

    private static List<WeatherMeasurement> GenerateMeasurements(int measurementCount)
    {
        var random = new Random();
        var stations = new[] { "New York", "London", "Dublin", "Cape Town" };
        var measurements = new List<WeatherMeasurement>(measurementCount);

        for (var index = 0; index < measurementCount; index++)
        {
            measurements.Add(new WeatherMeasurement
            {
                stationName = stations[random.Next(stations.Length)],
                temperature = Math.Round(
                    random.NextDouble() * (99.9 - (-99.9)) + (-99.9),
                    1)
            });
        }

        return measurements;
    }

    sealed class WeatherMeasurement
    {
        [Required]
        [JsonPropertyName("stationName")]
        public string stationName { get; set; }

        [Required]
        [JsonPropertyName("temperature")]
        public double temperature { get; set; }
    }
}
