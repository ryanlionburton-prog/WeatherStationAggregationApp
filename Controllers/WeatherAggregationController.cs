using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Weather_Agg.Services.Background;

namespace Weather_Agg.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class WeatherAggregationController : ControllerBase
    {
        private const int CopyBufferSize = 1024 * 1024;
        private const long MaximumUploadSizeBytes = 10L * 1024 * 1024 * 1024;
        private const long ProgressLogIntervalBytes = 1024L * 1024 * 1024;
        private readonly IWeatherAggregationJobQueue _jobQueue;
        private readonly ILogger<WeatherAggregationController> _logger;
        private readonly string _uploadDirectory;

        public WeatherAggregationController(
            IWeatherAggregationJobQueue jobQueue,
            ILogger<WeatherAggregationController> logger,
            IConfiguration configuration)
        {
            _jobQueue = jobQueue;
            _logger = logger;
            _uploadDirectory = configuration["WeatherAggregation:UploadDirectory"] ?? Path.Combine(Path.GetTempPath(), "WeatherAggregationUploads");
        }

        [HttpGet]
        public IEnumerable<string> Get() => ["WeatherAggregationController", "Works!"];

        [HttpPost]
        [Authorize]
        [Consumes("application/x-ndjson")]
        [DisableRequestSizeLimit]
        public async Task<IActionResult> Post(CancellationToken cancellationToken)
        {
            var uploadSlot = _jobQueue.TryAcquireUploadSlot();
            if (uploadSlot is null)
            {
                _logger.LogWarning("Rejected upload because the aggregation queue is at capacity");
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "The upload queue is full. Retry later.");
            }

            string? uploadPath = null;
            var slotTransferred = false;
            try
            {
                var bodySizeFeature = HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
                if (bodySizeFeature is { IsReadOnly: false })
                {
                    bodySizeFeature.MaxRequestBodySize = null;
                }

                if (Request.ContentLength > MaximumUploadSizeBytes)
                {
                    _logger.LogWarning(
                        "Rejected upload of {ContentLength} bytes; maximum is {MaximumUploadSizeBytes}",
                        Request.ContentLength,
                        MaximumUploadSizeBytes);
                    return StatusCode(StatusCodes.Status413PayloadTooLarge, "Uploads are limited to 10 GiB.");
                }

                Directory.CreateDirectory(_uploadDirectory);
                uploadPath = Path.Combine(_uploadDirectory, $"{Guid.NewGuid():N}.json");
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                _logger.LogInformation("Started receiving weather aggregation upload; declared length is {ContentLength} bytes",
                    Request.ContentLength);
                long bytesReceived = 0;
                long nextProgressLog = ProgressLogIntervalBytes;

                await using (var destination = new FileStream(
                    uploadPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    CopyBufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = GC.AllocateUninitializedArray<byte>(CopyBufferSize);
                    int bytesRead;
                    while ((bytesRead = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        if (bytesReceived > MaximumUploadSizeBytes - bytesRead)
                        {
                            _logger.LogWarning(
                                "Rejected streamed upload after exceeding {MaximumUploadSizeBytes} bytes",
                                MaximumUploadSizeBytes);
                            return StatusCode(StatusCodes.Status413PayloadTooLarge, "Uploads are limited to 10 GiB.");
                        }

                        await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                        bytesReceived += bytesRead;

                        if (bytesReceived >= nextProgressLog)
                        {
                            _logger.LogInformation(
                                "Received {BytesReceived} bytes for upload in {Elapsed}",
                                bytesReceived,
                                stopwatch.Elapsed);
                            nextProgressLog = bytesReceived + ProgressLogIntervalBytes;
                        }
                    }
                }

                if (bytesReceived == 0)
                {
                    _logger.LogWarning("Rejected empty weather aggregation upload");
                    return BadRequest("A newline-delimited JSON measurement is required.");
                }

                var jobId = _jobQueue.Enqueue(uploadPath, bytesReceived, uploadSlot);
                slotTransferred = true;
                uploadPath = null;
                _logger.LogInformation(
                    "Finished receiving upload {JobId}: {BytesReceived} bytes in {Elapsed}",
                    jobId,
                    bytesReceived,
                    stopwatch.Elapsed);

                return AcceptedAtAction(
                    nameof(GetJob),
                    new { jobId },
                    new { jobId, status = "Queued" });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("Upload canceled by the client");
                return new EmptyResult();
            }
            catch (IOException exception) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation(exception, "Client disconnected while uploading weather measurements");
                return new EmptyResult();
            }
            catch (IOException exception)
            {
                _logger.LogError(exception, "I/O failure while receiving a weather aggregation upload");
                return StatusCode(StatusCodes.Status507InsufficientStorage, "The upload could not be stored.");
            }
            catch (UnauthorizedAccessException exception)
            {
                _logger.LogError(exception, "Access denied while storing a weather aggregation upload");
                return StatusCode(StatusCodes.Status507InsufficientStorage, "The upload could not be stored.");
            }
            finally
            {
                if (!slotTransferred)
                {
                    uploadSlot.Dispose();
                }

                if (uploadPath is not null)
                {
                    try
                    {
                        System.IO.File.Delete(uploadPath);
                    }
                    catch (IOException exception)
                    {
                        _logger.LogError(exception, "Could not delete incomplete upload file {UploadPath}", uploadPath);
                    }
                    catch (UnauthorizedAccessException exception)
                    {
                        _logger.LogError(exception, "Access denied deleting incomplete upload file {UploadPath}", uploadPath);
                    }
                }
            }
        }

        [HttpGet("{jobId:guid}")]
        [Authorize]
        public IActionResult GetJob(Guid jobId)
        {
            var status = _jobQueue.GetStatus(jobId);
            return status is null ? NotFound() : Ok(status);
        }
    }
}
