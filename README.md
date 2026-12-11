# Audit Log Service

A tamper-evident audit log service built with ASP.NET Core and PostgreSQL.
Events are append-only and linked by a hash chain, so changes to past records can be detected.

Status: the write (`POST /audit/events`), query (`GET /audit/events`), verify (`GET /audit/verify`),
export (`GET /audit/export`), retention (`POST /audit/retention/run`), redaction (`POST /audit/redact`)
and compliance report (`GET /compliance/accounts/{accountId}/access`) endpoints work.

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
| Writer | `dev-writer-key` | Write, and everything that the reader key can do |
| Reader | `dev-reader-key` | Read only: query, verify and export |
| Admin | `dev-admin-key` | Read, archive old records and redact values. It cannot write events |
| Regulator | `dev-regulator-key` | The compliance report only. It gets 403 on every other endpoint |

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

## Export records

`GET /audit/export`

Send `X-Api-Key` with any valid key. Send exactly one of `resourceId` and `actorId`. The endpoint returns all
records of that resource or actor as a bundle that the receiver can check without a database and without a
secret key.

```
curl.exe "http://localhost:5052/audit/export?resourceId=ACC-123" -H "X-Api-Key: dev-reader-key" -o bundle.json
```

Quote the URL, because `&` has a special meaning in PowerShell. Archived records are included. A sensitive field
shows its commitment and never its real value.

Response (shortened):

```json
{
  "format": "audit-export-v1",
  "exportedAt": "2026-12-11T10:00:00.000000Z",
  "scope": { "type": "resourceId", "value": "ACC-123" },
  "recordCount": 1,
  "records": [
    {
      "sequence": 4,
      "eventType": "ACCOUNT_VIEWED",
      "actorId": "ravi",
      "resourceType": "CLIENT_ACCOUNT",
      "resourceId": "ACC-123",
      "payload": { "account": { "number": "sha256:..." }, "ip": "10.0.0.1" },
      "createdAt": "2026-12-10T16:09:45.009558Z",
      "contentHash": "...",
      "previousHash": "...",
      "recordHash": "...",
      "exportHash": "..."
    }
  ],
  "bundleHash": "..."
}
```

| Status | Meaning |
|---|---|
| 200 | The bundle. A scope with no records gives a valid bundle with `recordCount` 0 |
| 400 | Neither or both of `resourceId` and `actorId` were sent, or more than `Export:MaxRecords` records match |
| 401 | `X-Api-Key` missing or invalid |

### How a receiver checks a bundle

All hashes below are SHA-256 written as 64 lowercase hex characters, and fields are joined with `|`. No secret key
is needed. The same check is in the code as `BundleVerifier` (`src/AuditLog.Api/Export`).

1. `format` must be `audit-export-v1`.
2. Go through the records in order. The `sequence` must grow from record to record, and every record must belong
   to the scope (its `resourceId` or `actorId` equals `scope.value`).
3. Compute `contentHash` again: SHA-256 of the canonical JSON of the object with the keys `actorId`, `eventType`,
   `payload`, `resourceId` and `resourceType`. Canonical JSON means that keys are sorted at every level, there is no
   whitespace, arrays keep their order, and numbers are written in one normal form (`12.50` becomes `12.5`).
   It must equal the `contentHash` of the record. The rules are in section 3 of `docs/ARCHITECTURE.md`.
4. Compute the export chain. For the first record, `previousExportHash` is 64 zeros. Then
   `exportHash = SHA256(previousExportHash | sequence | createdAt | contentHash | previousHash | recordHash)`,
   using the text of each field as it is in the file. It must equal the `exportHash` of the record. The
   `exportHash` of a record is the `previousExportHash` of the next one.
5. `recordCount` must be the number of records.
6. `bundleHash = SHA256(format | scope.type | scope.value | exportedAt | recordCount | lastExportHash)`, where
   `lastExportHash` is the `exportHash` of the last record (64 zeros for an empty bundle). It must equal `bundleHash`.

| Problem found | Meaning |
|---|---|
| `UNSUPPORTED_FORMAT` | The format name is not known |
| `SEQUENCE_ORDER` | The sequences do not grow |
| `SCOPE_MISMATCH` | A record does not belong to the scope |
| `CONTENT_HASH_MISMATCH` | The fields of a record were changed |
| `EXPORT_HASH_MISMATCH` | A record was changed, removed, added or moved |
| `RECORD_COUNT_MISMATCH` | The count does not fit |
| `BUNDLE_HASH_MISMATCH` | The scope, the time, the count or the last record do not fit |

What this check cannot do: a bundle has no signature, so someone who changes a record and recomputes every hash
makes a bundle that passes. The sender should give `bundleHash` to the receiver through another channel (for
example in a message), and the receiver compares it with the file. The receiver also cannot know that a record of
the scope was left out. `previousHash` and `recordHash` come from the main chain, which uses a secret key, so the
receiver cannot check them. They are only covered by `exportHash`.

## Compliance report

`GET /compliance/accounts/{accountId}/access`

Send `X-Api-Key` with the regulator key. The endpoint lists the events that were recorded on one client account in a
period: who made them, when, and what kind of event it was. Archived records are included.

```
curl.exe "http://localhost:5052/compliance/accounts/ACC-123/access?from=2026-12-01T00:00:00Z&to=2026-12-31T00:00:00Z" -H "X-Api-Key: dev-regulator-key"
```

Quote the URL, because `&` has a special meaning in PowerShell.

| Parameter | Meaning |
|---|---|
| `from` | Required. Events recorded at or after this time |
| `to` | Required. Events recorded before this time |
| `page` | Page number, starting at 1 (default 1) |
| `pageSize` | Records per page (default 50, maximum 100) |

Times are UTC. Send them with a `Z`. A time without a zone is treated as UTC. `from` must not be after `to`, and
the range may be at most `Compliance:MaxRangeDays` days (1095 by default, about three years). Records are in the
order in which they were written.

Response (shortened):

```json
{
  "accountId": "ACC-123",
  "from": "2026-12-01T00:00:00Z",
  "to": "2026-12-31T00:00:00Z",
  "page": 1,
  "pageSize": 50,
  "entries": [
    {
      "sequence": 4,
      "createdAt": "2026-12-10T16:09:45.009558Z",
      "actorId": "ravi",
      "eventType": "ACCOUNT_VIEWED",
      "resourceId": "ACC-123",
      "archivedAt": null
    }
  ]
}
```

An empty `entries` list means that no event was recorded for the account in that period, or that there are no more
pages. The report has no payload, so it never shows a sensitive value.

| Status | Meaning |
|---|---|
| 200 | The report |
| 400 | `from` or `to` is missing, `from` is after `to`, the range is too long, or `page` or `pageSize` is below 1 |
| 401 | `X-Api-Key` missing or invalid |
| 403 | A valid key that is not the regulator key |

### What the applications must record

The report shows what the applications sent to this service. An access that no application recorded is not in it, and
nothing in the report says so. To make the report complete, every application that reads or changes the data of a
client account should send one event for each access:

- `resourceType` must be `CLIENT_ACCOUNT`, and `resourceId` must be the id of the account.
- `eventType` can be anything that describes the access, for example `ACCOUNT_VIEWED`, `ACCOUNT_UPDATED` or
  `PERMISSION_GRANTED`. There is no fixed list.
- `actorId` is the person or system that made the access.
- It is recommended to put `"outcome": "SUCCESS"` or `"outcome": "DENIED"` in the payload. The service does not read
  it and the report does not show it yet.

### What the report does not do

It does not show whether an access was refused, it does not show the state of the chain, it does not record who asked
for the report, and it is not a PDF or a dashboard. The reasons are in `docs/REQUIREMENTS.md` (entry 15). A regulator
cannot call `GET /audit/verify` with its key. The compliance team can run it with a reader key and pass the result on.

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
| `Export:MaxRecords` | Most records one export may hold (default 10000). A larger result returns 400 |
| `Compliance:MaxRangeDays` | Longest `from` to `to` range of a compliance report (default 1095) |
| `ApiKeys:Regulator` | Regulator key for the compliance report. Override with `ApiKeys__Regulator` |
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