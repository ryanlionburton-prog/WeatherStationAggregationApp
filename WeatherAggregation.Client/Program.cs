using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace WeatherAggregation.Client;

class Program
{
    static void Main(string[] args)
    {
        int measurementCount = -1;
        string endpoint = "", apiKey = "";

        WeatherAggregationClient client = new WeatherAggregationClient(new ConfigurationBuilder()
            .AddUserSecrets<WeatherAggregationClient>()
            .Build());

        client.RetreiveAndValidateConfiguration(ref measurementCount, ref endpoint, ref apiKey);

        var responseJson = client.SendMeasurements(measurementCount, endpoint, apiKey).Result.Result;

        if(string.IsNullOrEmpty(responseJson))
        {
            Console.WriteLine("Sending call to Server Failed.");
            return;
        }

        using var document = JsonDocument.Parse(responseJson);
        foreach (var result in document.RootElement.EnumerateArray())
        {
            Console.WriteLine(result.GetRawText());
        }

        return;
    }
}