using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using Weather_Agg.Services.Model.Data;
using Weather_Agg.Services.Service;

namespace Weather_Agg.Controllers
{
    [Route(template: "api/[controller]")]
    [ApiController]
    public class WeatherAggregationController : ControllerBase
    {
        private const long ParsingProgressInterval = 100_000;
        private readonly IWeatherAggregationService _weatherAggregationService;
        private readonly ILogger<WeatherAggregationController> _logger;

        public WeatherAggregationController(
            IWeatherAggregationService weatherAggregationService,
            ILogger<WeatherAggregationController> logger)
        {
            _weatherAggregationService = weatherAggregationService;
            _logger = logger;
        }

        // GET: HomeController
        [HttpGet]
        public IEnumerable<string> Get()
        {
            return new string[] { "Test", "Working!" };
        }

        // POST: HomeController/Create
        [HttpPost]
        [Authorize]
        [Consumes("application/x-ndjson")]
        public async Task<IActionResult> Post(CancellationToken ct)
        {
            if (Request == null)
            {
                return BadRequest("Invalid request data");
            }

            if (Request.Body == null)
            {
                return BadRequest("No data provided");
            }

            var requestId = HttpContext.TraceIdentifier;
            _logger.LogInformation( "Starting weather measurement request {RequestId}; content length {ContentLength}",
                                    requestId, Request.ContentLength);

            // Do NOT read Request.Body into a string or byte[].
            using var reader = new StreamReader(Request.Body);

            string? line;
            long lineNumber = 0;
            long malformedLineCount = 0;
            List<WeatherStation> stations = new();

            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("[") || line.StartsWith("]"))
                {
                    malformedLineCount++;
                    _logger.LogDebug("Skipping empty or array delimiter on line {LineNumber} for request {RequestId}",
                                     lineNumber, requestId);
                    continue;
                }

                WeatherStation? station;
                try
                {
                    station = JsonSerializer.Deserialize<WeatherStation>(line);
                }
                catch (JsonException exception)
                {
                    malformedLineCount++;
                    _logger.LogDebug(exception, "Skipping malformed JSON on line {LineNumber} for request {RequestId}",
                                     lineNumber, requestId);
                    continue;
                }

                if (station is null)
                {
                    _logger.LogWarning("JSON null encountered on line {LineNumber} for request {RequestId}",
                                        lineNumber, requestId);

                    return BadRequest($"Line {lineNumber} must contain a JSON object.");
                }

                stations.Add(station);
                if (stations.Count % ParsingProgressInterval == 0)
                {
                    _logger.LogInformation("Parsed {MeasurementCount} measurements for request {RequestId}; currently skipped {MalformedLineCount} lines",
                                            stations.Count,
                                            requestId,
                                            malformedLineCount);
                }
            }

            if (malformedLineCount > 0)
            {
                _logger.LogWarning("Skipped {MalformedLineCount} empty, delimiter, or malformed lines for request {RequestId}",
                                    malformedLineCount,
                                    requestId);
            }

            if (stations.Count == 0)
            {
                _logger.LogWarning("No valid measurements found for request {RequestId}", requestId);
                return BadRequest("No data provided");
            }

            _logger.LogInformation("Finished reading request {RequestId}: {MeasurementCount} measurements from {LineCount} lines; starting aggregation",
                                    requestId,
                                    stations.Count,
                                    lineNumber);

            var aggregationStopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                var result = (await _weatherAggregationService.UpdateTemperatures(stations)).ToList();
                _logger.LogInformation(
                    "Completed request {RequestId}: aggregated {MeasurementCount} measurements into {StationCount} stations in {Elapsed}",
                    requestId,
                    stations.Count,
                    result.Count,
                    aggregationStopwatch.Elapsed);
                return Ok(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger.LogInformation("Request {RequestId} was canceled during aggregation", requestId);
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Aggregation failed for request {RequestId}", requestId);
                throw;
            }
        }
    }
}
