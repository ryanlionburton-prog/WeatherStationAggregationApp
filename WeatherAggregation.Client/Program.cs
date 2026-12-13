using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace WeatherAggregation.Client;

class Program
{
    static async Task Main(string[] args)
    {
        using var cancellationSource = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationSource.Cancel();
        };

        int measurementCount = -1;
        string endpoint = "", apiKey = "";

        WeatherAggregationClient client = new WeatherAggregationClient(new ConfigurationBuilder()
            .AddUserSecrets<WeatherAggregationClient>()
            .Build());

        client.RetreiveAndValidateConfiguration(ref measurementCount, ref endpoint, ref apiKey);

        string responseJson;
        try
        {
            responseJson = await client.SendMeasurements(
                measurementCount,
                endpoint,
                apiKey,
                cancellationSource.Token);
        }
        catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
        {
            Console.WriteLine("Upload canceled.");
            return;
        }

        if (string.IsNullOrEmpty(responseJson))
        {
            Console.WriteLine("Sending call to Server Failed.");
            return;
        }

        using var document = JsonDocument.Parse(responseJson);
        if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("jobId", out var jobId))
        {
            var acceptedJobId = jobId.GetString();
            Console.WriteLine($"Upload accepted as job {acceptedJobId}.");
            Console.WriteLine($"Check job status at {endpoint.TrimEnd('/')}/{acceptedJobId}.");
            return;
        }

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var result in document.RootElement.EnumerateArray())
            {
                Console.WriteLine(result.GetRawText());
            }

            return;
        }

        Console.Error.WriteLine("The server returned an unexpected response format.");
    }
}