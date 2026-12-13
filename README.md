# Weather Aggregation

A .NET 10 API and console client for uploading weather measurements as newline-delimited JSON (NDJSON), then asynchronously computing each station's minimum, mean, and maximum temperature.

## Build and run

Prerequisites: .NET 10 SDK.

Build both projects from the repository root:

```powershell
dotnet build ".\Weather Agg.csproj"
dotnet build ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
```

Configure the API key as described below, then start the server using its HTTP launch profile:

```powershell
dotnet run --project ".\Weather Agg.csproj" --launch-profile http
```

The HTTP profile listens at `http://localhost:5285`. Start the console client in a second terminal:

```powershell
dotnet run --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
```

The client sends the configured number of generated measurements. Press Ctrl+C to cancel the upload. A successful upload prints the accepted job ID and the URL to poll for its status and result.

## API key and client configuration

The API requires the `X-API-Key` header. The server compares it with its configured `ApiKey:Value`. The client reads its configuration from .NET User Secrets using `ApiKey:Value`, `StationCount:Value`, and `ServiceUrl:Value`. Configure the server and client separately; use the same API key in both projects.

Set a server key (replace the example value with a secret of your own):

```powershell
dotnet user-secrets set "ApiKey:Value" "replace-with-a-long-random-secret" --project ".\Weather Agg.csproj"
```

Configure the client with the same key, the number of measurements to generate, and the API URL:

```powershell
dotnet user-secrets set "ApiKey:Value" "replace-with-a-long-random-secret" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
dotnet user-secrets set "StationCount:Value" "1000000" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
dotnet user-secrets set "ServiceUrl:Value" "http://localhost:5285/api/WeatherAggregation" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
```

Do not commit API keys to source control. For deployment, use an appropriate secret store or environment-based configuration. ASP.NET Core maps `ApiKey__Value` to `ApiKey:Value`:

```powershell
$env:ApiKey__Value = "replace-with-a-long-random-secret"
```

The client count is the number of generated measurements (despite the legacy configuration key name `StationCount`).

## Upload format and API usage

The upload endpoint is `POST /api/WeatherAggregation`. Send `Content-Type: application/x-ndjson`, the `X-API-Key` header, and one JSON object per line. Do not wrap the records in a JSON array or separate them with commas.

Example input:

```text
{"stationName":"Hamburg","temperature":12.0}
{"stationName":"Bulawayo","temperature":8.9}
{"stationName":"Hamburg","temperature":34.2}
```

A successful upload returns `202 Accepted` with a job ID:

```json
{"jobId":"bca15747-3b31-4cdf-aeaf-d1d6291d1a7f","status":"Queued"}
```

Poll `GET /api/WeatherAggregation/{jobId}` with the same API key. While running, the job status is `Queued` or `Processing`. When complete, it includes the record count and aggregated results, for example:

```json
{
  "jobId": "bca15747-3b31-4cdf-aeaf-d1d6291d1a7f",
  "status": "Completed",
  "bytesReceived": 135,
  "recordsProcessed": 3,
  "results": [
	{ "stationName": "Hamburg", "min": 12.0, "mean": 23.1, "max": 34.2 },
	{ "stationName": "Bulawayo", "min": 8.9, "mean": 8.9, "max": 8.9 }
  ]
}
```

The response shown is illustrative; job IDs, byte counts, timestamps, and JSON property order vary. Invalid NDJSON, empty lines, or invalid measurements cause the job to fail; inspect its status for the error. Job status is available for 24 hours after completion, then expires.

The API key is also required for `GET /api/WeatherAggregation/{jobId}`. The controller's existing root `GET /api/WeatherAggregation` action is public and returns a small health-like response.

## Station name normalization

Station names are normalized before aggregation and in results:

- The first letter of each whitespace-separated word is uppercase; other letters are lowercase.
- Punctuation and whitespace are preserved.
- Comparisons use the normalized name, so casing variants such as `st. john's`, `ST. JOHN'S`, and `St. John's` aggregate as one station and return `St. John's`.

For example, `NEW YORK` returns as `New York`, and `rio de janeiro` returns as `Rio De Janeiro`.

## Assumptions and design decisions

- The request is UTF-8 NDJSON: one complete JSON object per line, each containing a station name and temperature. Blank lines and malformed objects are rejected during background processing.
- A valid upload contains at least one measurement. Temperature and station-name constraints are enforced by the service model's validation attributes.
- The endpoint accepts uploads up to 10 GiB (10 × 1024³ bytes). The action disables Kestrel's default request-body limit and enforces this application limit while reading, including when `Content-Length` is absent.
- Uploads are staged to a configurable directory, `WeatherAggregation:UploadDirectory`; when unset, the system temporary directory's `WeatherAggregationUploads` folder is used. The file is deleted after processing.
- A bounded in-process queue accepts at most four active uploads/jobs. Additional uploads receive `503 Service Unavailable` while capacity is exhausted.
- Processing starts after the whole request has been received and stored. The API responds `202` rather than keeping the upload connection open during aggregation.
- The queue and job status are in memory. Restarting the process loses queued work and status; this implementation is intended for a single process, not durable multi-instance operation.
- The aggregation service retains the `IEnumerable<WeatherStation>` API for enumerable callers and uses an async-enumerable overload for the streamed NDJSON worker. The MVC action reads `Request.Body` directly rather than model-binding the 10 GiB body.

## Performance and operational considerations

- The client creates records lazily and serializes them into a fixed-size buffer, avoiding a list or serialized string proportional to the upload size. It uses chunked transfer when the length is unknown, and the API accepts bodies without `Content-Length`.
- The server writes request bytes to disk in 1 MiB chunks and then parses one line/object at a time. RAM usage does not grow with total upload size, though it does depend on the longest individual line and the number of distinct station names.
- Ensure the upload directory has enough free space for concurrent uploads (up to four files, each approaching the 10 GiB cap). Use fast storage with adequate write capacity; configure `WeatherAggregation:UploadDirectory` to place temporary files on an appropriate volume.
- Reverse proxies, gateways, hosting platforms, and client/network infrastructure may impose their own body-size, idle-timeout, or total-duration limits. Configure those separately to support uploads up to 10 GiB.
- Logs report upload progress in 1 GiB increments and processing progress every million records. The client also reports generation milestones every million measurements.
- The job result is held in memory and returned by the status endpoint. The implementation is intended for a small number of distinct stations; an unbounded number of unique station names would increase memory use and result size.
