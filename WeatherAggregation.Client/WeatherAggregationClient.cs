using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using WeatherAggregation.Client.Configuration;
using WeatherAggregation.Client.Model.Data;

namespace WeatherAggregation.Client;

public class WeatherAggregationClient(
    IConfiguration configuration)
{
    private readonly string _stationsCount = ConfigurationOptions.StationCount;

    private readonly string _serviceUrl = ConfigurationOptions.ServiceUrl;

    private readonly string _apiKey = ConfigurationOptions.ApiKey;

    private readonly IConfiguration _configuration = configuration;

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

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

    public async Task<string> SendMeasurements(int measurementCount,
                                               string endpoint,
                                               string apiKey,
                                               CancellationToken cancellationToken = default)
    {
        var jsonOptions = JsonOptions;

        try
        {
            ArgumentOutOfRangeException.ThrowIfNegative(measurementCount);

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Add("X-API-Key", apiKey);
            request.Content = new NdjsonContent(GenerateMeasurements(measurementCount), jsonOptions);

            using var response = await HttpClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellationToken);

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Request failed ({(int)response.StatusCode} {response.StatusCode}): {responseJson}");
                return "";
            }

            return responseJson;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine("Measurement upload canceled.");
            throw;
        }
        catch (HttpRequestException ex)
        {
            Console.Error.WriteLine($"Request failed: {ex.Message}");
            return "";
        }
    }

    private static IEnumerable<WeatherMeasurement> GenerateMeasurements(int measurementCount)
    {
        var random = new Random();
        var stations = new[] { "New York", "London", "Dublin", "Cape Town" };

        for (var index = 0; index < measurementCount; index++)
        {
            yield return new WeatherMeasurement
            {
                stationName = stations[random.Next(stations.Length)],
                temperature = Math.Round(random.NextDouble() * (99.9 - (-99.9)) + (-99.9),1)
            };
        }
    }

    private sealed class NdjsonContent : HttpContent
    {
        private readonly IEnumerable<WeatherMeasurement> _measurements;
        private readonly JsonSerializerOptions _jsonOptions;

        public NdjsonContent(IEnumerable<WeatherMeasurement> measurements, JsonSerializerOptions jsonOptions)
        {
            _measurements = measurements;
            _jsonOptions = jsonOptions;
            Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            WriteLinesAsync(stream, CancellationToken.None);

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            WriteLinesAsync(stream, cancellationToken);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        private async Task WriteLinesAsync(Stream stream, CancellationToken cancellationToken)
        {
            await using var writer = new StreamWriter(
                stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                bufferSize: 64 * 1024,
                leaveOpen: true)
            {
                NewLine = "\n"
            };

            foreach (var measurement in _measurements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var line = JsonSerializer.Serialize(measurement, _jsonOptions);
                await writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            }

            await writer.FlushAsync(cancellationToken);
        }
    }
}
