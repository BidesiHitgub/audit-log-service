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
| payload | jsonb | Caller | Event-specific detail as a JSON object (max 64 KB). |
| createdAt | timestamptz | Server | Time the record was saved. |
| contentHash | text (64 hex chars) | Server | Hash of the event content. Used to check whether a repeated key carries the same data. |
| previousHash | text (64 hex chars) | Server | recordHash of the previous record. The first record uses a defined genesis value. |
| recordHash | text (64 hex chars) | Server | Hash of this record, which links it into the chain. The exact formula is defined in the next section. |

### Decisions

- **Database:** PostgreSQL, run through Docker Compose. The connection string comes from configuration and the schema is created by EF Core migrations at startup, so the project runs on any machine without manual database setup. PostgreSQL supports transactions and row locking, which keep the chain consistent when writes arrive at the same time.
- **Timestamp:** There is one timestamp, `createdAt`, and the server sets it. The caller's clock can be wrong or manipulated, so the audit trail relies on server time. Limitation: if an event happened earlier and is sent late, the record shows the time it was received, not the time it happened.
- **Append-only:** The API only offers add (POST) and read (GET). There is no update or delete endpoint.
- **Sequence:** The service assigns it inside a locked transaction as last sequence + 1. It does not use database auto-increment, because a failed insert can still consume a number and leave a gap that would look like tampering.
- **Duplicate key:** `idempotencyKey` has a unique constraint. If two requests with the same key arrive together, only one insert succeeds and the other returns the existing record.

## 2. Hash chain design

### Algorithm

SHA-256, written as 64 lowercase hex characters. It is a standard algorithm and is built into .NET.

### Formulas

```
contentHash = SHA256( canonicalJson({ eventType, actorId, resourceType, resourceId, payload }) )

recordHash  = SHA256( sequence | createdAt | contentHash | previousHash )
```

- `canonicalJson` is defined in section 3.
- The fields of `recordHash` are joined with `|` in exactly this order.
- `createdAt` is formatted as UTC ISO 8601 with exactly 6 fractional digits. PostgreSQL stores microseconds while .NET keeps 7 digits, so the value is truncated before hashing. The value hashed at write time is then identical to the value read back during verification.
- `previousHash` of record N is the `recordHash` of record N-1.

### Genesis value

The first record uses `previousHash` = 64 zeros. It has the same length as a real hash.

### Why two hashes

- `contentHash` excludes `createdAt`, so a retry of the same event gives the same value. This is how a repeated Idempotency-Key with the same data (200) is told apart from different data (409).
- `recordHash` includes `sequence` and `createdAt`, so changing the order or the time, or removing a record, breaks the chain.

### Where the format lives

The timestamp format, the separator and the genesis value are constants in code, not configuration. They are part of the hash, so changing them would make every existing record fail verification. Settings that can change safely (connection string, API keys, page size, payload limit, verify batch size) stay in configuration.

### Not included in the hash

`idempotencyKey` is a retry helper and not event content, so it is in neither hash.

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

Write flow, inside one database transaction:

1. Validate the request (API key, Idempotency-Key header present, payload is an object up to 64 KB).
2. Start the transaction and take a transaction-level advisory lock (`pg_advisory_xact_lock` with a fixed key). Only one write holds it at a time, the others wait.
3. Look up the `idempotencyKey`. If it exists, compare `contentHash`: same returns 200 with the original record, different returns 409. The transaction ends here.
4. Read the last record. `sequence` = last + 1, and `previousHash` = its `recordHash` (or the genesis value if the table is empty).
5. Set `createdAt`, compute `contentHash` and `recordHash`, insert the row, commit. The lock is released on commit.

Safety net: unique constraints on `sequence` and on `idempotencyKey`. If the lock logic ever had a bug, the database would refuse the second row with the same number, so the failure would be visible instead of silently splitting the chain.

Trade-off: all writes run one after another, which limits throughput. This is acceptable for the prototype and keeps the chain simple to reason about and test.

## 5. API design

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /audit/events` | writer key | Add an event. Requires the `Idempotency-Key` header. |
| `GET /audit/events` | reader or writer key | Query events with filters and pagination. |
| `GET /audit/verify` | reader or writer key | Walk the full chain and report the result. |

There is no update or delete endpoint.

### Write responses

| Status | Meaning |
|---|---|
| 201 | New record created. |
| 200 | Same Idempotency-Key and same data, the original record is returned. |
| 400 | Header missing, payload not a JSON object, payload above 64 KB, or a required field missing. |
| 401 | API key missing or invalid. |
| 403 | Reader key used to write. |
| 409 | Same Idempotency-Key with different data. |

### Query

- Filters, any combination: `actorId`, `resourceType`, `resourceId`, `eventType`, `from`, `to`.
- `from` and `to` apply to `createdAt`.
- Order is ascending by `sequence` by default, with an optional `order` parameter.
- Pagination uses `pageSize` and a `cursor` (the last `sequence` seen).
- Default and maximum page size come from configuration. A larger request is capped at the maximum.

## 6. Chain verification

`GET /audit/verify` walks the chain from the first record to the last record that existed when the call started. Records are read in batches (size from configuration), so memory use stays flat on large tables. Only the previous record's hash is carried between batches.

For each record the checks run in this order, and the first failure stops the walk:

| Violation type | Meaning |
|---|---|
| `SEQUENCE_GAP` | The sequence number is not previous + 1 (a record was removed or inserted). |
| `PREVIOUS_HASH_MISMATCH` | `previousHash` is not the previous record's `recordHash`. |
| `CONTENT_HASH_MISMATCH` | The recomputed `contentHash` differs from the stored one (event fields changed). |
| `RECORD_HASH_MISMATCH` | The recomputed `recordHash` differs from the stored one. |

Response: `{ intact, recordsChecked, firstViolation: { sequence, type } }`.

If someone changes a record and also recomputes its hashes, the next record's `previousHash` no longer matches, so the break is reported at the following sequence number.

## 7. Components, trade-offs and limitations

### Components

- **Controllers:** audit events (write and query) and audit verify.
- **Filters:** an API key filter (401/403) and an action filter that rejects a request without the `Idempotency-Key` header (400).
- **Services:** write service (locked flow), query service, chain verifier.
- **Helpers:** `CanonicalJson` and hash format constants. They are the only place where hash input is built.
- **Data:** EF Core `DbContext` and migrations on PostgreSQL.

### Trade-offs and limitations

- Writes are serialized, which limits throughput (section 4).
- Verification only validates hashes. It does not detect deletion of the last record(s), because nothing after them points back, and it does not detect a database administrator recomputing the whole chain. Signed checkpoints would address this but are not built.
- `actorId` is supplied by the caller and is not verified, so a holder of the writer key can record events under any actor name.
- Two shared API keys, no per-user identity.
- Idempotency keys are stored with the record and never expire.
- Payload shape is not validated per `eventType`.
- A database administrator can still change data. The design makes this detectable, it does not make it impossible.