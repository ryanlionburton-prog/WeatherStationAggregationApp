using Microsoft.Extensions.Configuration;
using System.Buffers;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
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
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private const int WriteBufferSize = 64 * 1024;
    private static readonly byte[] LineEnding = [(byte)'\n'];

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

    public async Task<string> SendMeasurements(
        int measurementCount,
        string endpoint,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(measurementCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Add("X-API-Key", apiKey);
            request.Content = new NdjsonContent(GenerateMeasurements(measurementCount));

            Console.WriteLine($"Streaming {measurementCount:N0} measurements to {endpoint}.");
            using var response = await HttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Request failed ({(int)response.StatusCode} {response.StatusCode}): {responseJson}");
                return string.Empty;
            }

            Console.WriteLine($"Upload request completed with {(int)response.StatusCode} {response.StatusCode}.");
            return responseJson;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine("Measurement upload canceled.");
            throw;
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine($"Measurement upload failed: {exception.Message}");
            return string.Empty;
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
                temperature = Math.Round(
                    random.NextDouble() * (99.9 - (-99.9)) + (-99.9),
                    1)
            };

            if ((index + 1) % 1_000_000 == 0)
            {
                Console.WriteLine($"Generated {index + 1:N0} measurements for streaming.");
            }
        }
    }

    private sealed class NdjsonContent : HttpContent
    {
        private readonly IEnumerable<WeatherMeasurement> _measurements;

        public NdjsonContent(IEnumerable<WeatherMeasurement> measurements)
        {
            _measurements = measurements;
            Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            WriteMeasurementsAsync(stream, _measurements, CancellationToken.None);

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            WriteMeasurementsAsync(stream, _measurements, cancellationToken);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        private static async Task WriteMeasurementsAsync(
            Stream stream,
            IEnumerable<WeatherMeasurement> measurements,
            CancellationToken cancellationToken)
        {
            var buffer = new ArrayBufferWriter<byte>(WriteBufferSize);
            foreach (var measurement in measurements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (var jsonWriter = new Utf8JsonWriter(buffer))
                {
                    JsonSerializer.Serialize(jsonWriter, measurement, JsonOptions);
                    jsonWriter.Flush();
                }

                buffer.Write(LineEnding);
                if (buffer.WrittenCount >= WriteBufferSize)
                {
                    await stream.WriteAsync(buffer.WrittenMemory, cancellationToken);
                    buffer.Clear();
                }
            }

            if (buffer.WrittenCount > 0)
            {
                await stream.WriteAsync(buffer.WrittenMemory, cancellationToken);
            }
        }
    }

    private sealed class WeatherMeasurement
    {
        [Required]
        [JsonPropertyName("stationName")]
        public string stationName { get; set; } = string.Empty;

        [Required]
        [JsonPropertyName("temperature")]
        public double temperature { get; set; }
    }
}
