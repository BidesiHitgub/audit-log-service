# Architecture

## 1. Data model

The service stores an append-only history of events in one PostgreSQL table. Each row is one event. Every row also carries hashes that link it to the row before it, so any change to past data can be detected.

### Table: audit_events

| Column | Type (PostgreSQL) | Set by | Purpose |
|---|---|---|---|
| sequence | bigint, primary key | Server | Serial number of the record (1, 2, 3...). Defines the order of the chain and makes a missing record visible as a gap. |
| idempotencyKey | text, unique | Caller (header) | Unique identifier of the event. A repeated key means a retry, not a new event. |
| eventType | text | Caller | What happened, for example USER_LOGIN. |
| actorId | text | Caller | Who or what caused the event. |
| resourceType | text | Caller | Type of the affected resource, for example CLIENT_ACCOUNT. |
| resourceId | text | Caller | The specific resource affected, for example ACC-123. |
| payload | jsonb | Caller | Event-specific detail as a JSON object (max 64 KB). A field that the caller named in `sensitiveFields` holds a commitment (`sha256:...`) here, never the real value. |
| createdAt | timestamptz | Server | Time the record was saved. |
| contentHash | text (64 hex chars) | Server | Hash of the event content. Used to check whether a repeated key carries the same data. |
| previousHash | text (64 hex chars) | Server | recordHash of the previous record. The first record uses a defined genesis value. |
| recordHash | text (64 hex chars) | Server | Keyed hash (HMAC) of this record, which links it into the chain. Without the secret key a changed record cannot get a valid value. The formula is defined in section 2. |
| archivedAt | timestamptz, nullable | Server | Set when the record is archived by the retention run. It is empty for records that are still active. It is not part of any hash. |

### Table: chain_head

| Column | Type (PostgreSQL) | Set by | Purpose |
|---|---|---|---|
| id | integer, primary key, always 1 | Server | A check constraint (`id = 1`) lets the table hold one row at most. |
| hash | text (64 hex chars) | Server | Keyed hash (HMAC) of the latest sequence. It is replaced in the same transaction as every new record. Verification compares it with the end of the chain, so a deleted last record is found. |

### Table: sensitive_values

| Column | Type (PostgreSQL) | Set by | Purpose |
|---|---|---|---|
| sequence | bigint, part of the primary key | Server | The record the value belongs to. |
| fieldPath | text, part of the primary key | Server | Dot path into the payload, for example `account.number`. |
| value | text, nullable | Server | The real value, kept apart from the chain. It is emptied when the value is redacted. |
| redactedAt | timestamptz, nullable | Server | Set when the value was redacted. It is not part of any hash. |

### Decisions

- **Database:** PostgreSQL, run through Docker Compose. The connection string comes from configuration and the schema is created by EF Core migrations at startup, so the project runs on any machine without manual database setup. PostgreSQL supports transactions and row locking, which keep the chain consistent when writes arrive at the same time.
- **Timestamp:** There is one timestamp, `createdAt`, and the server sets it. The caller's clock can be wrong or manipulated, so the audit trail relies on server time. Limitation: if an event happened earlier and is sent late, the record shows the time it was received, not the time it happened.
- **Append-only:** No endpoint changes or deletes the content of a record. The API can change two things after a record is written, and neither is part of any hash: the retention run fills `archivedAt`, and a redaction empties a real value in `sensitive_values`. The record itself, its payload and its hashes never change.
- **Sequence:** The service assigns it inside a locked transaction as last sequence + 1. It does not use database auto-increment, because a failed insert can still consume a number and leave a gap that would look like tampering.
- **Duplicate key:** `idempotencyKey` has a unique constraint. If two requests with the same key arrive together, only one insert succeeds and the other returns the existing record.
- - **Chain head:** A second table with one row remembers the latest sequence as a keyed hash. It is updated under the same lock and in the same transaction as the record, so the two never disagree. Limitation: someone who saved an older head can delete the last record and put the old head back.
- **Retention:** Archiving is a soft delete. The record stays in the table and only `archivedAt` is filled, so the chain stays complete and verification reads every record. A record is archived when its `createdAt` is older than the configured window (`Retention:Days`, 365 by default). Limitation: `archivedAt` is not covered by any hash, so a change to it in the database is not detected.
- - **Redaction:** The hashes are made from the payload with the commitments, and the real values live in `sensitive_values`, so removing a real value changes nothing that was hashed and the chain stays valid. The row of a redacted value stays, with `value` empty and `redactedAt` set, so it is visible that a redaction happened. Limitation: a field that was stored in plain text cannot be redacted later without breaking the chain.

## 2. Hash chain design

### Algorithm

SHA-256, written as 64 lowercase hex characters. `contentHash` is a plain SHA-256. `recordHash` and the chain head are HMAC-SHA256, which means SHA-256 mixed with a secret key. Both are standard algorithms and are built into .NET.

### Formulas

```
contentHash = SHA256( canonicalJson({ eventType, actorId, resourceType, resourceId, payload }) )

recordHash  = HMAC-SHA256( chainKey, sequence | createdAt | contentHash | previousHash )

headHash    = HMAC-SHA256( chainKey, "head" | latestSequence )
```

- `canonicalJson` is defined in section 3.
- `payload` in `contentHash` is the payload as it is stored. A field that the caller named in `sensitiveFields` holds a commitment there (see below), so the hashes never depend on a real sensitive value.
- The fields of `recordHash` are joined with `|` in exactly this order.
- `createdAt` is formatted as UTC ISO 8601 with exactly 6 fractional digits. PostgreSQL stores microseconds while .NET keeps 7 digits, so the value is truncated before hashing. The value hashed at write time is then identical to the value read back during verification.
- `previousHash` of record N is the `recordHash` of record N-1.
- `chainKey` is a secret that comes from configuration (`Security:ChainKey`), not from the database.

### Genesis value

The first record uses `previousHash` = 64 zeros. It has the same length as a real hash.

### Why two hashes

- `contentHash` is plain and excludes `createdAt`, so a retry of the same event gives the same value. This is how a repeated Idempotency-Key with the same data (200) is told apart from different data (409).
- `recordHash` includes `sequence` and `createdAt`, so changing the order or the time, or removing a record, breaks the chain. It is keyed, so someone without the key cannot change a record and recompute the hashes after it. The hash formula is not secret, and without a key a database administrator could rebuild the whole chain.

### The chain head

A table `chain_head` always holds exactly one row, with `headHash` for the latest sequence. It is updated in the same transaction and under the same lock as every new record. Verification compares it with the end of the chain. A deleted last record is found this way, because nothing after it points back, but the head still remembers it. The word `"head"` in the formula keeps a head value from ever being equal to a record hash.

### Commitment to a sensitive value

```
salt       = HMAC-SHA256( chainKey, "salt" | idempotencyKey | fieldPath )
commitment = "sha256:" + SHA256( salt | fieldPath | value )
```

- For every path in `sensitiveFields`, the service replaces the real value in the payload with its commitment before it computes any hash. The real value is stored in `sensitive_values` in the same transaction.
- Redaction removes the real value from `sensitive_values`. The payload, with the commitment, and every hash stay as they were, so verification is not affected.
- The salt comes from the secret key, the idempotency key and the path, and is not random. A retry of the same request then gives the same commitment and the same `contentHash`, so it is answered with 200 and not taken for a conflict. Two events with the same value get different commitments, because their idempotency keys differ.
- The salt is not stored. Someone who knows the secret key and the idempotency key can compute it and guess a value with few possibilities, for example an account number. A database dump alone does not allow that.

### The export bundle

`GET /audit/export` returns the records of one `resourceId` or one `actorId` as a bundle that the receiver can check without a database and without a secret key. The main chain cannot be used for this, because its `recordHash` is keyed. The records of one resource also do not follow each other in the main chain, because the sequences between them belong to other resources. So the bundle has a chain of its own, made with plain SHA-256.

```
exportHash_1 = SHA256( genesis         | sequence | createdAt | contentHash | previousHash | recordHash )
exportHash_n = SHA256( exportHash_n-1  | sequence | createdAt | contentHash | previousHash | recordHash )

bundleHash   = SHA256( format | scopeType | scopeValue | exportedAt | recordCount | lastExportHash )
```

- The fields are joined with `|`. `genesis` is the same 64 zeros as in the main chain, and `lastExportHash` is the genesis value for an empty bundle.
- `createdAt` and `exportedAt` are the text in the bundle, in the same format as in the main chain (UTC, six fractional digits). The receiver hashes the text that it sees.
- `format` is `audit-export-v1`. It is part of the hash and must never change for that format name.
- `previousHash` and `recordHash` are the keyed hashes of the main chain, carried unchanged. They are covered by `exportHash`, but the receiver cannot check them, because it has no key.
- The bundle holds the fields of each record, the commitment of a sensitive field and never its real value, and no `archivedAt`. Archived records are included.

The receiver checks, in this order, and stops at the first problem:

| Violation type | Meaning |
|---|---|
| `UNSUPPORTED_FORMAT` | The format name is not known. |
| `SEQUENCE_ORDER` | The sequences do not grow from record to record. |
| `SCOPE_MISMATCH` | A record does not belong to the scope of the bundle. |
| `CONTENT_HASH_MISMATCH` | `contentHash` computed from the fields (section 3) differs from the one in the record. |
| `EXPORT_HASH_MISMATCH` | The export chain does not fit: a record was changed, removed, added or moved. |
| `RECORD_COUNT_MISMATCH` | `recordCount` is not the number of records. |
| `BUNDLE_HASH_MISMATCH` | `bundleHash` does not fit the scope, the time, the count and the last export hash. |

The same check is in the code as `BundleVerifier`, which uses plain SHA-256 only. The README describes the steps for a receiver.

At most `Export:MaxRecords` records are exported (10000 by default), and a larger result is refused with 400. An export only reads, so it does not take the chain lock, and it does not change anything.

What the check cannot do: there is no signature, so someone who changes a record and recomputes `contentHash`, the export chain and `bundleHash` makes a bundle that passes. The sender should give `bundleHash` to the receiver through another channel. The receiver also cannot know that a record was left out, because the records of a scope are not numbered. A signature of `bundleHash` with a private key kept by the service is a future improvement.

### The secret key

The service does not start, write or verify when the key is not configured. The key must not change, because every existing `recordHash` and every commitment was made with it, and a new key would make every existing record fail verification. Key rotation is not supported.

### Where the format lives

The timestamp format, the separator and the genesis value are constants in code, not configuration. They are part of the hash, so changing them would make every existing record fail verification. Settings that can change safely (connection string, API keys, page size, payload limit, verify batch size) stay in configuration.

### Not included in the hash

`idempotencyKey`, `archivedAt` and the contents of `sensitive_values` are in neither hash. `idempotencyKey` is a retry helper and not event content, `archivedAt` is a visibility flag, and the real sensitive values are kept apart from the chain on purpose.

## 3. Canonical JSON

The same data must always produce the same bytes, otherwise verification reports tampering that did not happen. For example `{"a":1,"b":2}` and `{"b":2,"a":1}` hold the same data but hash differently unless they are written in one fixed form.

Rules:

- Object keys are sorted by ordinal comparison at every nesting level.
- No whitespace between tokens.
- Arrays keep their original order.
- Output is UTF-8, and strings are escaped by one fixed routine.
- Numbers are written in one normalized form, so `1.50` and `1.5` give the same bytes.
- `null` values are kept.
- The five event fields are built into one JSON object and canonicalized as a whole.

The same function is used when writing and when verifying. During verification the payload is read back from `jsonb` (which may reorder keys) and canonicalized again, so both sides produce the same bytes.

## 4. Concurrency

Problem: two requests arrive together, both read the same last record, and both create the next record from it. The chain would split in two.

Write flow:

Before the service (HTTP layer, in filters):

1. The API key filter returns 401 for a missing or invalid key and 403 for a reader key.
2. The Idempotency-Key filter returns 400 when the header is missing.

Inside the write service:

3. Validate the request (required fields, payload is a JSON object up to 64 KB). If it is not valid, return 400. Otherwise compute `contentHash`.
4. The repository starts a transaction and takes a transaction-level advisory lock (`pg_advisory_xact_lock` with a fixed key). Only one write holds it at a time, the others wait.
5. Look up the `idempotencyKey`. If it exists, compare `contentHash`: same returns 200 with the original record, different returns 409. The transaction ends here.
6. Read the last record. `sequence` = last + 1, and `previousHash` = its `recordHash` (or the genesis value if the table is empty).
7. Set `createdAt`, compute `recordHash`, insert the row and commit. The lock is released on commit.

## 5. API design

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /audit/events` | writer key | Add an event. Requires the `Idempotency-Key` header. |
| `GET /audit/events` | reader, writer or admin key | Query events with filters and pagination. |
| `GET /audit/verify` | reader, writer or admin key | Walk the full chain and report the result (section 6). |
| `GET /audit/export` | reader, writer or admin key | Export the records of one resource or one actor as a bundle that the receiver can check (section 2). |
| `POST /audit/retention/run` | admin key | Archive the records that are older than the retention window. |
| `POST /audit/redact` | admin key | Remove the real value of a sensitive field. |
| `GET /compliance/accounts/{accountId}/access` | regulator key | Report the recorded access to one client account in a period. |

No endpoint changes or deletes the content of a record. After a record is written the API can change only two things, and neither is part of any hash: the retention run fills `archivedAt`, and a redaction empties a real value in `sensitive_values`.

### Authentication

Four API keys from configuration, sent in the `X-Api-Key` header and compared in fixed time. A missing or invalid key returns 401. A valid key that is not allowed on an endpoint returns 403.

| Key | Allowed |
|---|---|
| Reader | Query, verify and export. |
| Writer | Write, and everything that the reader key can do. |
| Admin | Archive and redact, and everything that the reader key can do. It cannot write events. |
| Regulator | The compliance endpoint only. It gets 403 on every other endpoint. |

The writer key cannot archive or redact. The reader, writer and admin keys get 403 on the compliance endpoint. If the regulator key is not configured, nobody can use that endpoint.

### Write

The body has `eventType`, `actorId`, `resourceType`, `resourceId` and `payload`. It can also have `sensitiveFields`, a list of dot paths into the payload such as `account.number`. The real value of each listed field is kept apart from the chain, and the payload keeps a commitment in its place (section 2). A path must lead to a string or a number in the payload, a path may not be empty or listed twice, and at most 20 paths are allowed.

| Status | Meaning |
|---|---|
| 201 | New record created. |
| 200 | Same Idempotency-Key and same data, the original record is returned. |
| 400 | Header missing, payload not a JSON object, payload above 64 KB, a required field missing, or a sensitive path that is not valid. |
| 401 | API key missing or invalid. |
| 403 | A key that is not the writer key was used to write. |
| 409 | Same Idempotency-Key with different data. |

### Query

`GET /audit/events` can be called with the reader, writer or admin key. All parameters are optional.

- Filters, any combination: `actorId`, `resourceType`, `resourceId`, `eventType`, `from`, `to`.
- `from` and `to` apply to `createdAt`. `from` is inclusive and `to` is exclusive.
- Times are UTC. A time without a zone is taken as UTC, because the server's own time zone would give different results on different machines. A time with an offset is converted to UTC.
- If both `from` and `to` are sent, `from` must not be after `to` and the range must not be longer than 90 days (configurable). With only one of them, or none, the range is open.
- Archived records are hidden unless `includeArchived=true` is sent. They carry `archivedAt` in the response.
- Order is ascending by `sequence` by default, with an optional `order=desc`.
- Pagination uses `page` (starting at 1) and `pageSize`. The default page size is 50 and the maximum is 100, both from configuration. A larger request is capped at the maximum.
- The response has `items`, `page` and `pageSize`. There is no total count, so a client asks for the next page until the list is empty or shorter than `pageSize`.
- The payload of a record shows the commitment for a sensitive field. No endpoint returns a real sensitive value.
- An invalid parameter (`page` or `pageSize` below 1, an unknown `order`, a bad range) returns 400 with the problems listed. A missing or invalid key returns 401.

### Retention

`POST /audit/retention/run` archives every record whose `createdAt` is older than `Retention:Days` (365 by default, configurable) and returns how many were archived and the cutoff time. Archiving fills `archivedAt` and does not touch the content or the hashes, so verification still reads every record and the chain stays complete. It does not take the chain lock, because it never changes a record that a write depends on. Records inside the window are not changed, and a second run archives nothing new. A missing or invalid window is a configuration error. The responses are 200, 401 for a bad key and 403 for any valid key that is not the admin key.

### Redaction

`POST /audit/redact` takes `sequence` and `fieldPath` and removes the real value of that sensitive field. The row in `sensitive_values` stays, with `value` empty and `redactedAt` set. It changes only that row, so the record, its payload and its hashes stay as they were, and verification is not affected. It does not take the chain lock.

| Status | Meaning |
|---|---|
| 200 | The value was redacted, or it was redacted before (`redacted` or `alreadyRedacted`). |
| 400 | `sequence` or `fieldPath` is missing or not valid. |
| 401 | API key missing or invalid. |
| 403 | A valid key that is not the admin key. |
| 404 | No sensitive value was stored for this sequence and field. |

A retry of a write request after the value was redacted returns the original record with 200, and the value is not stored again.

### Export

`GET /audit/export` takes exactly one of `resourceId` and `actorId` and returns a bundle with the records of that resource or actor, in the order of their sequence. It only reads, so it does not take the chain lock.

The bundle has `format`, `exportedAt`, `scope` (`type` and `value`), `recordCount`, `records` and `bundleHash`. Each record has `sequence`, `eventType`, `actorId`, `resourceType`, `resourceId`, `payload`, `createdAt`, `contentHash`, `previousHash`, `recordHash` and `exportHash`. Archived records are included. A sensitive field shows its commitment and never its real value. The formulas and the check that the receiver makes are in section 2.

| Status | Meaning |
|---|---|
| 200 | The bundle. A scope with no records gives a valid bundle with `recordCount` 0. |
| 400 | Neither or both of `resourceId` and `actorId` were sent, or more than `Export:MaxRecords` records match. |
| 401 | API key missing or invalid. |

### Compliance report

`GET /compliance/accounts/{accountId}/access` reports which events were recorded on one client account in a period. It can be called with the regulator key only. It reads the records through the same repository method as the query endpoint, so the two cannot disagree about which records match. It only reads, so it does not take the chain lock.

- An event counts as access when its `resourceType` is `CLIENT_ACCOUNT` and its `resourceId` is the account. Every event type counts, and there is no fixed list.
- `from` and `to` are both required. `from` is inclusive and `to` is exclusive, `from` must not be after `to`, and the range may be at most `Compliance:MaxRangeDays` (1095 days by default). Times are UTC, and a time without a zone is taken as UTC.
- Archived records are always included.
- Records are in the order in which they were written. Paging uses `page` and `pageSize`, with the same default (50) and maximum (100) as the query endpoint.
- The response has `accountId`, `from`, `to`, `page`, `pageSize` and `entries`. Each entry has `sequence`, `createdAt`, `actorId`, `eventType`, `resourceId` and `archivedAt`. It has no payload, so a regulator sees no sensitive value and not even its commitment.

| Status | Meaning |
|---|---|
| 200 | The report. An account with no events gives an empty `entries` list. |
| 400 | `from` or `to` is missing, `from` is after `to`, the range is too long, `page` or `pageSize` is below 1, or `page` is too large. |
| 401 | API key missing or invalid. |
| 403 | A valid key that is not the regulator key. |

What the report does not show: the outcome of an access, the state of the chain, and who asked. The reasons are in the requirements (entry 15).

## 6. Chain verification

`GET /audit/verify` can be called with a reader key or a writer key. It reads the end of the chain (the last sequence and the chain head) in one statement, so both belong to the same moment. Records added while the check runs are not part of it, and cannot cause a false result.

The chain is read from the first record to that last sequence, in batches (size from configuration), so memory use stays flat on large tables. Only the `recordHash` of the previous record is carried from one batch to the next.

For each record the checks run in this order, and the first failure stops the walk:

| Violation type | Meaning |
|---|---|
| `SEQUENCE_GAP` | The sequence number is not previous + 1 (a record was removed or inserted). |
| `PREVIOUS_HASH_MISMATCH` | `previousHash` is not the previous record's `recordHash`. |
| `CONTENT_HASH_MISMATCH` | The recomputed `contentHash` differs from the stored one (event fields changed). |
| `RECORD_HASH_MISMATCH` | The recomputed keyed `recordHash` differs from the stored one. |

After the walk, the end of the chain is compared with the chain head:

| Violation type | Meaning |
|---|---|
| `CHAIN_HEAD_MISMATCH` | The head does not match the last sequence, or the head row is missing. A deleted last record is found this way. |

Response: `{ intact, recordsChecked, firstViolation: { sequence, type } }`. The status is 200 in both cases, because the check itself worked. `recordsChecked` is the number of records found valid before the first problem. For `CHAIN_HEAD_MISMATCH` the `sequence` is the last sequence found in the table, or 0 when the table is empty.

If someone changes a record and also recomputes its hashes, the keyed `recordHash` cannot be made without the secret key, so the change is reported at that record. If the key is known, the next record's `previousHash` no longer matches, so the break is reported at the following sequence number.

The service does not verify, write or start when `Security:ChainKey` is not configured.

Not detected:

- Someone who knows the secret key can rewrite the chain and the head.
- Someone who saved an older head can delete the last record and put the old head back.
- A change to `idempotencyKey`, because it is not part of the hash.
- A change to `redactedAt`, or to the contents of `sensitive_values`, because they are not part of the hash.

## 7. Components, trade-offs and limitations

### Components

The prototype uses a single API project with layers separated by folders, plus a separate test project. This keeps the prototype simple, and the layers can be moved into libraries later.

- **Controllers:** `AuditEventsController` (write), `AuditEventsQueryController` (query), `AuditVerifyController` (verify), `AuditExportController` (export), `AuditRetentionController` (archive), `AuditRedactionController` (redact) and `ComplianceController` (access report). They stay thin and only map the result of the service to an HTTP status code.
- **Filters:** an API key filter (401/403, with the reader, writer, admin and regulator roles) and an action filter that rejects a request without the `Idempotency-Key` header (400). These are HTTP concerns, so they live outside the service.
- **Interfaces:** the contracts for services and repositories, kept in one `Interfaces` folder.
- **Services:** `AuditWriteService` holds the business logic for writing: request validation, the commitments for sensitive fields, the duplicate decision, sequence assignment and hashing. `AuditReadService` validates the query (page size, order, time range), converts times to UTC and asks the repository for a page. It also walks the chain for verification. `AuditExportService` checks the scope, reads the records of one resource or actor and builds the bundle with its export chain. `AuditRetentionService` works out the cutoff from the configured window and asks the repository to archive older records. `AuditRedactionService` checks the request and asks the repository to remove a real value. `AuditComplianceService` checks the period and the paging of an access report, builds the filter for the events on one client account and shapes the entries.
- **Repositories:** `AuditRepository` holds the database access for writing: the transaction, the advisory lock, the queries, the chain head update, the real sensitive values, the archive update and the redaction update. The lock lives only on the write side. `AuditReadRepository` only reads: filtered pages, the end of the chain, batches of records for verification and the records of one scope for an export. It does not take the chain lock. The query endpoint and the access report use the same method of it to find records.
- **Hashing:** `CanonicalJson`, `EventHasher` (record hash, head hash and the commitment), `ExportHasher` (the plain SHA-256 hashes of a bundle) and `CommonConstants`. They are the only place where hash input is built. The constants that are part of a hash (separator, timestamp format, genesis value, export format name) must never change. `CommonConstants` also holds the resource type `CLIENT_ACCOUNT`, which is not part of any hash.
- **Redaction:** `SensitivePayload` reads the value at a dot path of the payload and replaces it with a commitment.
- **Verification:** `ChainChecker` checks one record of the main chain, and `ViolationType` lists its violation types.
- **Export:** `BundleVerifier` is the check that a receiver makes on a bundle. It uses plain SHA-256 only, so it needs no database and no secret key. `BundleViolationType` lists its violation types.
- **Models:** request and response models are kept separate from the database entity, so the API does not change when the table changes. The entries of an access report have no payload field.
- **Data:** the EF Core `DbContext`, the `AuditEvent`, `ChainHead` and `SensitiveValue` entities and migrations on PostgreSQL.

### Trade-offs and limitations

- Writes are serialized, which limits throughput (section 4).
- Query pagination uses page numbers. On a very large table a high page number is slow, because the database reads the earlier rows and skips them. A cursor based on `sequence` would be faster. The access report pages the same way.
- There are no indexes on the filter columns (`actor_id`, `resource_type`, `resource_id`, `event_type`, `created_at`, `archived_at`), so a query, an export or an access report over a very large table can be slow. Every index would slow down each insert, and inserts run inside the chain lock. When the data grows, `actor_id` and `(resource_type, resource_id)` are the first columns to index.
- Verification reads the whole chain in one request, so on a very long chain it can be slow and may time out.
- Retention is a soft delete. It hides old records from queries but does not remove the data, so it does not meet a privacy need by itself. Redaction is meant for that.
- The retention run does not start on its own, and it does not leave an audit event of who archived what. The same is true for a redaction, an export and an access report.
- `archivedAt` and `redactedAt` are not part of any hash, so a change to them in the database is not detected. Anyone with the admin key can hide old records from normal queries and remove real sensitive values.
- A field must be named in `sensitiveFields` when the event is written. A field that was stored in plain text cannot be redacted later without breaking the chain.
- Until a value is redacted, the real value is stored in plain text in `sensitive_values`, in the same database. Only strings and numbers can be redacted, and a redaction cannot be undone.
- The salt of a commitment comes from the secret key, the idempotency key and the path, and is not stored. Someone who knows the key and the idempotency key can recompute it and guess a value with few possibilities, such as an account number. A random salt kept in the sensitive table would close this, but a retry would then need another way to tell that it is the same request.
- After a redaction nobody can check a commitment against the real value, because the value is gone.
- An export bundle has no signature. Someone who changes a record and recomputes the content hash, the export chain and the bundle hash makes a bundle that passes the receiver's check. The sender should give the bundle hash to the receiver through another channel. A signature with a private key kept by the service would close this.
- The receiver of a bundle cannot know that a record of the scope was left out, because the records of a scope are not numbered. The keyed hashes of the main chain are in the bundle, but the receiver cannot check them without the secret key.
- An export is read in one request and is limited to `Export:MaxRecords` records. A larger scope has to be split by the caller.
- The access report is only as complete as what the applications recorded. An access that no application sent as an event is not in it, and nothing in the report tells the regulator so. An event that touches the account but is stored under another resource is not found either.
- The access report does not show the outcome of an access (allowed or refused). An application can put an `outcome` in the payload, but the service does not read it. It does not show the state of the chain either, and a regulator cannot call `/audit/verify` with its key.
- There is one regulator key for all regulators, so the service cannot tell who asked, and nothing records that a report was read. A period longer than `Compliance:MaxRangeDays` has to be split by the caller.
- The secret key (`Security:ChainKey`) protects the chain against someone who does not have it. Someone who knows the key can rewrite the chain and the chain head.
- Someone who saved an older chain head can delete the last record and put the old head back, and verification passes. Keeping the head outside the database would close this.
- There is one secret key and no key rotation. A new key would make every existing record fail verification. The key in `appsettings.Development.json` is a public demo value and must not be used outside local development.
- A change to `idempotencyKey` in the database is not detected, because it is not part of the hash.
- `actorId` is supplied by the caller and is not verified, so a holder of the writer key can record events under any actor name.
- Four shared API keys (reader, writer, admin, regulator), no per-user identity.
- Idempotency keys are stored with the record and never expire.
- Payload shape is not validated per `eventType`.
- A database administrator can still change data. The design makes this detectable, it does not make it impossible.