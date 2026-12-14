# Weather Station Aggregation

A .NET 10 Web API that accepts weather measurements and returns minimum, mean, and maximum temperatures grouped by station.

## Build and run

Install the .NET 10 SDK. From the repository root, build the API and client:

```powershell
dotnet build ".\WeatherStationAggregation.csproj"
dotnet build ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
```

Configure the server API key (see [API key and secrets](#api-key-and-secrets)), then start the API with its HTTP profile:

```powershell
dotnet run --project ".\WeatherStationAggregation.csproj" --launch-profile http
```

The HTTP profile listens at `http://localhost:5285`. The Swagger UI is enabled in the Development environment. With the `https` launch profile, it opens at `https://localhost:7066/swagger` (the profile also exposes HTTP on port 5285).

## API key and secrets

The protected POST endpoint expects the `X-API-Key` header. The API compares it with `ApiKey:Value` from configuration. Store the API key in .NET User Secrets for local development instead of checking it into source control:

```powershell
dotnet user-secrets set "ApiKey:Value" "replace-with-a-long-random-secret" --project ".\WeatherStationAggregation.csproj"
```

The console client also reads its own User Secrets store. Set its API key, measurement count, and service URL there:

```powershell
dotnet user-secrets set "ApiKey:Value" "replace-with-a-long-random-secret" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
dotnet user-secrets set "StationCount:Value" "1000000" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
dotnet user-secrets set "ServiceUrl:Value" "http://localhost:5285/api/WeatherAggregation" --project ".\WeatherAggregation.Client\WeatherAggregation.Client.csproj"
```

For deployment, supply the key through a secret manager or environment configuration. ASP.NET Core maps double underscores to configuration colons:

```powershell
$env:ApiKey__Value = "replace-with-a-long-random-secret"
```

## Request format

`POST /api/WeatherAggregation` accepts one JSON object per line. Include the API key and send the request as JSON:

```powershell
$headers = @{ "X-API-Key" = "replace-with-a-long-random-secret" }
$body = @'
{"stationName":"Hamburg","temperature":12.0}
{"stationName":"Bulawayo","temperature":8.9}
{"stationName":"Hamburg","temperature":34.2}
'@
Invoke-RestMethod -Uri "http://localhost:5285/api/WeatherAggregation" -Method Post -Headers $headers -ContentType "application/json" -Body $body
```

The controller processes lines independently. Blank lines, JSON array delimiters, and malformed JSON lines are skipped; a JSON `null` line is rejected. Valid station objects are aggregated and returned synchronously. An empty request or a request with no valid station objects returns `400 Bad Request`.

**Client format note:** the current console client serializes its generated measurements as a JSON array, while this controller expects one JSON object per line. Use the line-delimited request example above for this endpoint; the console client must be changed to emit newline-delimited objects before it can successfully send to this controller.

## Example output

```json
[
  {
	"stationName": "Hamburg",
	"min": 12.0,
	"mean": 23.1,
	"max": 34.2
  },
  {
	"stationName": "Bulawayo",
	"min": 8.9,
	"mean": 8.9,
	"max": 8.9
  }
]
```

Station names are normalized when grouping and returning results: the first letter of each whitespace-separated word is uppercase, remaining letters are lowercase, and punctuation and spacing are preserved. For example, `st. john's`, `ST. JOHN'S`, and `St. John's` are grouped together and returned as `St. John's`.

## Assumptions and design decisions

- **No database persistence was requested.** This implementation does not write measurements or results to a database. Measurements are held in memory while the request is processed. If persistence is introduced later, make it configurable, including a way to disable it for privacy-sensitive deployments. The applicable EU data-protection requirements and retention policy should be confirmed with the organization's privacy/legal owner; this README is not a compliance determination.
- **No cloud object storage was requested.** Uploads are read from the HTTP request and are not stored in AWS S3, Azure Blob Storage, or another object store.
- **Input is line-delimited JSON.** Each measurement is expected to be a JSON object with `stationName` and `temperature` fields. Valid objects are deserialized and passed to the aggregation service. Data-annotation validation is provided on the model, but the controller currently skips malformed JSON lines and does not explicitly invoke model validation for each parsed record.
- **The API responds synchronously.** An async queue/background processing service was considered, but was judged unnecessary for this exercise. The request remains open until all lines are read and aggregation finishes.
- **The service groups on normalized station names.** Comparisons are ordinal after normalization, so casing variants are combined.
- **The controller logs request IDs, parsing progress, malformed-line totals, and aggregation duration.** Individual measurement values and API keys are not included in those application logs.

## Performance considerations

- The controller reads the request body line by line rather than first copying the entire body to a string. However, it currently stores all valid `WeatherStation` records in a `List` before aggregation, so memory usage grows with the number of input records. This implementation is not suitable for arbitrarily large uploads without further changes.
- For larger data volumes, stream records directly into a streaming aggregation implementation or a bounded asynchronous queue. If adding a queue, consider backpressure, cancellation, failure reporting, and durable job state.
- Avoid logging full request bodies. For production, also configure request-size and timeout limits at the server, proxy, and hosting layers based on expected traffic.
