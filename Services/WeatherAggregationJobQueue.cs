using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Weather_Agg.Services.Model.Data;
using Weather_Agg.Services.Service;

namespace Weather_Agg.Services.Background;

public interface IWeatherAggregationJobQueue
{
    IDisposable? TryAcquireUploadSlot();

    Guid Enqueue(string filePath, long bytesReceived, IDisposable uploadSlot);

    WeatherAggregationJobStatus? GetStatus(Guid jobId);
}

public sealed record WeatherAggregationJobStatus(
    Guid JobId,
    string Status,
    long BytesReceived,
    long? RecordsProcessed,
    DateTimeOffset AcceptedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<WeatherStationAggregation>? Results,
    string? Error);

public sealed class WeatherAggregationJobQueue : BackgroundService, IWeatherAggregationJobQueue
{
    private const int MaximumActiveJobs = 4;
    private static readonly TimeSpan StatusRetention = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Channel<QueuedUpload> _uploads = Channel.CreateBounded<QueuedUpload>(
        new BoundedChannelOptions(MaximumActiveJobs)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    private readonly SemaphoreSlim _availableSlots = new(MaximumActiveJobs, MaximumActiveJobs);
    private readonly ConcurrentDictionary<Guid, WeatherAggregationJobStatus> _statuses = new();
    private readonly IWeatherAggregationService _aggregationService;
    private readonly ILogger<WeatherAggregationJobQueue> _logger;

    public WeatherAggregationJobQueue(
        IWeatherAggregationService aggregationService,
        ILogger<WeatherAggregationJobQueue> logger)
    {
        _aggregationService = aggregationService;
        _logger = logger;
    }

    public IDisposable? TryAcquireUploadSlot() =>_availableSlots.Wait(0) ? new UploadSlot(_availableSlots) : null;

    public Guid Enqueue(string filePath, long bytesReceived, IDisposable uploadSlot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(uploadSlot);

        RemoveExpiredStatuses();
        var jobId = Guid.NewGuid();
        var acceptedAt = DateTimeOffset.UtcNow;
        _statuses[jobId] = new WeatherAggregationJobStatus(jobId, "Queued", bytesReceived, null, acceptedAt, null, null, null, null);

        if (!_uploads.Writer.TryWrite(new QueuedUpload(jobId, filePath, uploadSlot)))
        {
            _statuses.TryRemove(jobId, out _);
            throw new InvalidOperationException("The upload queue is no longer accepting jobs.");
        }

        _logger.LogInformation("Accepted aggregation job {JobId} with {BytesReceived} bytes", jobId, bytesReceived);
        return jobId;
    }

    public WeatherAggregationJobStatus? GetStatus(Guid jobId) =>_statuses.TryGetValue(jobId, out var status) ? status : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var upload in _uploads.Reader.ReadAllAsync(stoppingToken))
            {
                await ProcessUploadAsync(upload, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Stopping aggregation worker; cleaning up queued uploads");
        }
        finally
        {
            while (_uploads.Reader.TryRead(out var upload))
            {
                MarkFailed(upload.JobId, "Processing stopped before the job started.");
                DeleteUploadFile(upload);
                upload.UploadSlot.Dispose();
            }
        }
    }

    private async Task ProcessUploadAsync(QueuedUpload upload, CancellationToken cancellationToken)
    {
        UpdateStatus(upload.JobId, current => current with
        {
            Status = "Processing",
            StartedAt = DateTimeOffset.UtcNow
        });
        _logger.LogInformation("Started processing aggregation job {JobId}", upload.JobId);

        try
        {
            await using var stream = new FileStream(
                upload.FilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var measurements = ReadMeasurementsAsync(stream, cancellationToken);
            var result = await _aggregationService.UpdateTemperatures(
                measurements,
                recordCount => _logger.LogInformation(
                    "Aggregation job {JobId} processed {RecordCount} measurements",
                    upload.JobId,
                    recordCount),
                cancellationToken);

            UpdateStatus(upload.JobId, current => current with
            {
                Status = "Completed",
                RecordsProcessed = result.RecordCount,
                CompletedAt = DateTimeOffset.UtcNow,
                Results = result.Aggregations
            });
            _logger.LogInformation(
                "Completed aggregation job {JobId}: processed {RecordCount} records into {StationCount} stations",
                upload.JobId,
                result.RecordCount,
                result.Aggregations.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            MarkFailed(upload.JobId, "Processing was canceled during application shutdown.");
            _logger.LogWarning("Processing aggregation job {JobId} was canceled", upload.JobId);
        }
        catch (JsonException exception)
        {
            MarkFailed(upload.JobId, "The request body is not valid newline-delimited JSON measurements.");
            _logger.LogError(exception, "Invalid JSON in aggregation job {JobId}", upload.JobId);
        }
        catch (InvalidDataException exception)
        {
            MarkFailed(upload.JobId, exception.Message);
            _logger.LogWarning(exception, "Invalid measurement in aggregation job {JobId}", upload.JobId);
        }
        catch (Exception exception)
        {
            MarkFailed(upload.JobId, "The upload could not be processed.");
            _logger.LogError(exception, "Failed to process aggregation job {JobId}", upload.JobId);
        }
        finally
        {
            DeleteUploadFile(upload);
            upload.UploadSlot.Dispose();
        }
    }

    private static async IAsyncEnumerable<WeatherStation?> ReadMeasurementsAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1024 * 1024,
            leaveOpen: true);

        long lineNumber = 0;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                throw new InvalidDataException($"NDJSON line {lineNumber} is empty.");
            }

            WeatherStation? measurement;
            try
            {
                measurement = JsonSerializer.Deserialize<WeatherStation>(line, JsonOptions);
            }
            catch (JsonException exception)
            {
                throw new JsonException($"Invalid JSON on NDJSON line {lineNumber}.", exception);
            }

            yield return measurement;
        }
    }

    private void DeleteUploadFile(QueuedUpload upload)
    {
        try
        {
            File.Delete(upload.FilePath);
        }
        catch (IOException exception)
        {
            _logger.LogError(exception, "Could not delete upload file for job {JobId}", upload.JobId);
        }
        catch (UnauthorizedAccessException exception)
        {
            _logger.LogError(exception, "Access denied deleting upload file for job {JobId}", upload.JobId);
        }
    }

    private void MarkFailed(Guid jobId, string message) =>
        UpdateStatus(jobId, current => current with
        {
            Status = "Failed",
            CompletedAt = DateTimeOffset.UtcNow,
            Error = message
        });

    private void UpdateStatus(Guid jobId, Func<WeatherAggregationJobStatus, WeatherAggregationJobStatus> update)
    {
        _statuses.AddOrUpdate(
            jobId,
            _ => throw new InvalidOperationException($"Status for job {jobId} was not registered."),
            (_, current) => update(current));
    }

    private void RemoveExpiredStatuses()
    {
        var expiredBefore = DateTimeOffset.UtcNow - StatusRetention;
        foreach (var (jobId, status) in _statuses)
        {
            if (status.CompletedAt is { } completedAt && completedAt < expiredBefore)
            {
                _statuses.TryRemove(jobId, out _);
            }
        }
    }

    private sealed record QueuedUpload(Guid JobId, string FilePath, IDisposable UploadSlot);

    private sealed class UploadSlot(SemaphoreSlim semaphore) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}
