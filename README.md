# Audit Log Service

A tamper-evident audit log service built with ASP.NET Core and PostgreSQL.
Events are append-only and linked by a hash chain, so changes to past records can be detected.

Status: the write (`POST /audit/events`), query (`GET /audit/events`), verify (`GET /audit/verify`),
retention (`POST /audit/retention/run`) and redaction (`POST /audit/redact`) endpoints work.
Export and compliance reporting are being added.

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
| Admin | `dev-admin-key` | Read, archive old records and redact values. It cannot write events |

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

To keep a value out of the chain, list its path in `sensitiveFields`. The payload then holds a commitment
(`sha256:...`) in place of the real value, and the real value is stored apart, so it can be redacted later
(see "Redact a sensitive value"). A path must lead to a string or a number in the payload. A path may not be
empty or listed twice, and at most 20 paths are allowed.

```json
{
  "eventType": "ACCOUNT_VIEWED",
  "actorId": "ravi",
  "resourceType": "CLIENT_ACCOUNT",
  "resourceId": "ACC-123",
  "payload": { "account": { "number": "1234567890" }, "ip": "10.0.0.1" },
  "sensitiveFields": ["account.number"]
}
```

A field that was not listed when the event was written cannot be redacted later.

```
curl.exe -i -X POST http://localhost:5052/audit/events -H "X-Api-Key: dev-writer-key" -H "Idempotency-Key: demo-1" -H "Content-Type: application/json" --data-binary "@body.json"
```

Responses:

| Status | Meaning |
|---|---|
| 201 | New record created |
| 200 | Same `Idempotency-Key` and same data: the original record is returned |
| 400 | `Idempotency-Key` header missing, a required field missing, the payload is not a JSON object or is larger than 64 KB, or a path in `sensitiveFields` is not valid |
| 401 | `X-Api-Key` missing or invalid |
| 403 | A reader key was used to write |
| 409 | Same `Idempotency-Key` with different data |


## Query events

`GET /audit/events`

Send `X-Api-Key` with any valid key (reader, writer or admin). All parameters are optional and can be combined.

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
| `includeArchived` | `true` to also return archived records. By default they are hidden |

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
      "recordHash": "...",
      "archivedAt": null
    }
  ],
  "page": 1,
  "pageSize": 10
}
```

For a field that was listed in `sensitiveFields`, the payload shows the commitment. No endpoint returns a real value.

An empty `items` list means there are no more records. There is no total count, so keep asking for the next page until the list is empty or shorter than `pageSize`.

| Status | Meaning |
|---|---|
| 200 | The page of events (the list can be empty) |
| 400 | A parameter is not valid. The response lists the problems in `errors` |
| 401 | `X-Api-Key` missing or invalid |

## Verify the chain

`GET /audit/verify`

Send `X-Api-Key` with a reader key or a writer key. The endpoint walks the whole chain and reports whether it is intact.

```
curl.exe http://localhost:5052/audit/verify -H "X-Api-Key: dev-reader-key"
```

Response when the chain is intact:

```json
{
  "intact": true,
  "recordsChecked": 3,
  "firstViolation": null
}
```

Response when a record was changed directly in the database:

```json
{
  "intact": false,
  "recordsChecked": 2,
  "firstViolation": { "sequence": 3, "type": "CONTENT_HASH_MISMATCH" }
}
```

The status is 200 in both cases. `recordsChecked` is the number of records found valid before the first problem.

| Violation type | Meaning |
|---|---|
| `SEQUENCE_GAP` | A record is missing or was inserted: the sequence number is not the expected one |
| `PREVIOUS_HASH_MISMATCH` | The link to the previous record is broken |
| `CONTENT_HASH_MISMATCH` | The fields of the event were changed |
| `RECORD_HASH_MISMATCH` | The hash of the record does not match (for example the time was changed, or the record was rebuilt without the secret key) |
| `CHAIN_HEAD_MISMATCH` | The end of the chain does not match the chain head, for example the last record was deleted |

To try it, change a record in the database and verify again:

```
docker compose exec db psql -U auditlog -d auditlog -c "UPDATE audit_events SET actor_id = 'hacker' WHERE sequence = 3;"
```

| Status | Meaning |
|---|---|
| 200 | The check ran. The body says whether the chain is intact |
| 401 | `X-Api-Key` missing or invalid |

## Archive old records

`POST /audit/retention/run`

Send `X-Api-Key` with the admin key. The endpoint archives every record that is older than the retention
window (`Retention:Days`, 365 by default). Archiving is a soft delete: the record stays in the table and the
chain stays complete, so verification still passes. Archived records are hidden from queries unless
`includeArchived=true` is sent.

```
curl.exe -X POST http://localhost:5052/audit/retention/run -H "X-Api-Key: dev-admin-key"
```

Response:

```json
{
  "archived": 7,
  "cutoffUtc": "2025-12-11T10:00:00Z"
}
```

| Status | Meaning |
|---|---|
| 200 | The run finished. `archived` is the number of records archived now |
| 401 | `X-Api-Key` missing or invalid |
| 403 | A valid key that is not the admin key |

Archiving hides data, it does not delete it. To remove sensitive values from a record, redaction is used.

## Redact a sensitive value

`POST /audit/redact`

Send `X-Api-Key` with the admin key. The endpoint removes the real value of a field that was listed in
`sensitiveFields`. The record, its payload and its hashes do not change, so verification still passes.

```
curl.exe -X POST http://localhost:5052/audit/redact -H "X-Api-Key: dev-admin-key" -H "Content-Type: application/json" --data-binary "@redact.json"
```

Body (`redact.json`):

```json
{ "sequence": 4, "fieldPath": "account.number" }
```

Response:

```json
{ "status": "redacted" }
```

| Status | Meaning |
|---|---|
| 200 | `redacted`, or `alreadyRedacted` when the value was removed before |
| 400 | `sequence` or `fieldPath` is missing or not valid |
| 401 | `X-Api-Key` missing or invalid |
| 403 | A valid key that is not the admin key |
| 404 | No sensitive value was stored for this sequence and field |

A redaction cannot be undone. Sending the original write request again after a redaction returns the
original record, and the value is not stored again.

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
| `Retention:Days` | Records older than this many days are archived by the retention run (default 365) |
| `ApiKeys:Admin` | Admin key for the retention run. Override with `ApiKeys__Admin` |

The keys and the database password in this repository are demo values for local development only.
Outside Development no keys are configured, so every request returns 401 until real keys are set.

`Security:ChainKey` is required: the service does not start without it. The demo key in
`appsettings.Development.json` is public and must not be used anywhere else. Do not change the key
after records exist, because every existing record would fail verification. If you used an older
version of this project, clear the table first (`TRUNCATE TABLE audit_events, chain_head;`).

## Database

The schema is created by EF Core migrations, which are applied when the app starts.
To create a new migration you need the EF Core tool:

```
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> -o Data/Migrations
```

## Documentation

See the `docs` folder: requirements, architecture, and the AI usage log.