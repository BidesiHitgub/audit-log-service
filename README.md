# Audit Log Service

A tamper-evident audit log service built with ASP.NET Core and PostgreSQL.
Events are append-only and linked by a hash chain, so changes to past records can be detected.

Status: work in progress. The write endpoint (`POST /audit/events`) and the query endpoint
(`GET /audit/events`) work. The verify endpoint is being added.

## Requirements

- .NET 11 SDK
- Docker (with Docker Compose)

## Run locally

1. Start PostgreSQL:

   ```
   docker compose up -d
   ```

   Check that the container is healthy:

   ```
   docker compose ps
   ```

2. Run the API (the database table is created automatically on startup):

   ```
   cd src/AuditLog.Api
   dotnet run
   ```

3. Check that it works. Use the address printed in the terminal (for example http://localhost:5052).
   Open it in a browser, or run the command below. On Windows PowerShell use `curl.exe`,
   because `curl` there is an alias that shows a security prompt.

   ```
   curl http://localhost:5052/health
   ```

   Expected response: `{"status":"ok"}`

## Write an event

`POST /audit/events`

Headers:

| Header | Value |
|---|---|
| `X-Api-Key` | A writer key (see below) |
| `Idempotency-Key` | Required. A unique value for each event, for example a GUID. Sending the same key again is treated as a retry |
| `Content-Type` | `application/json` |

Demo keys for local development (from `appsettings.Development.json`):

| Role | Key | Allowed |
|---|---|---|
| Writer | `dev-writer-key` | Write and read |
| Reader | `dev-reader-key` | Read only |

Example body:

```json
{
  "eventType": "USER_LOGIN",
  "actorId": "ravi",
  "resourceType": "CLIENT_ACCOUNT",
  "resourceId": "ACC-123",
  "payload": { "ip": "10.0.0.1" }
}
```

Example request (save the body as `body.json`):

```
curl.exe -i -X POST http://localhost:5052/audit/events -H "X-Api-Key: dev-writer-key" -H "Idempotency-Key: demo-1" -H "Content-Type: application/json" --data-binary "@body.json"
```

Responses:

| Status | Meaning |
|---|---|
| 201 | New record created |
| 200 | Same `Idempotency-Key` and same data: the original record is returned |
| 400 | `Idempotency-Key` header missing, a required field missing, or the payload is not a JSON object or is larger than 64 KB |
| 401 | `X-Api-Key` missing or invalid |
| 403 | A reader key was used to write |
| 409 | Same `Idempotency-Key` with different data |


## Query events

`GET /audit/events`

Send `X-Api-Key` with a reader key or a writer key. All parameters are optional and can be combined.

| Parameter | Meaning |
|---|---|
| `actorId` | Only events by this actor |
| `resourceType`, `resourceId` | Only events on this resource |
| `eventType` | Only events of this type |
| `from` | Only events recorded at or after this time |
| `to` | Only events recorded before this time |
| `order` | `asc` (default) or `desc`, by sequence |
| `page` | Page number, starting at 1 (default 1) |
| `pageSize` | Records per page (default 50, maximum 100). A larger value is capped at 100 |

Times are UTC. Send them with a `Z`, for example `2026-12-10T00:00:00Z`.
A time without a zone is treated as UTC. `from` and `to` filter on the time the server recorded the event.
If both are sent, `from` must not be after `to` and the range must not be longer than 90 days.

Example (quote the URL, because `&` has a special meaning in PowerShell):

```
curl.exe "http://localhost:5052/audit/events?actorId=ravi&pageSize=10" -H "X-Api-Key: dev-reader-key"
```

Response:

```json
{
  "items": [
    {
      "sequence": 1,
      "idempotencyKey": "demo-1",
      "eventType": "USER_LOGIN",
      "actorId": "ravi",
      "resourceType": "CLIENT_ACCOUNT",
      "resourceId": "ACC-123",
      "payload": { "ip": "10.0.0.1" },
      "createdAt": "2026-12-10T16:09:45.009558Z",
      "contentHash": "...",
      "previousHash": "...",
      "recordHash": "..."
    }
  ],
  "page": 1,
  "pageSize": 10
}
```

An empty `items` list means there are no more records. There is no total count, so keep asking for the next page until the list is empty or shorter than `pageSize`.

| Status | Meaning |
|---|---|
| 200 | The page of events (the list can be empty) |
| 400 | A parameter is not valid. The response lists the problems in `errors` |
| 401 | `X-Api-Key` missing or invalid |

## Run the tests

```
dotnet test src/AuditLog.slnx
```

Docker must be running. The integration tests start their own PostgreSQL container
(Testcontainers), separate from the development database.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings:Default` | PostgreSQL connection. The default in `appsettings.Development.json` matches `docker-compose.yml`. Override with the environment variable `ConnectionStrings__Default` |
| `ApiKeys:Writer`, `ApiKeys:Reader` | API keys. Override with `ApiKeys__Writer` and `ApiKeys__Reader` |
| `Limits:MaxPayloadBytes` | Maximum payload size (default 65536) |
| `Limits:DefaultPageSize` | Records per page when `pageSize` is not sent (default 50) |
| `Limits:MaxPageSize` | Largest page size allowed (default 100) |
| `Limits:MaxQueryRangeDays` | Longest `from` to `to` range allowed (default 90) |

The keys and the database password in this repository are demo values for local development only.
Outside Development no keys are configured, so every request returns 401 until real keys are set.

## Database

The schema is created by EF Core migrations, which are applied when the app starts.
To create a new migration you need the EF Core tool:

```
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> -o Data/Migrations
```

## Documentation

See the `docs` folder: requirements, architecture, and the AI usage log.