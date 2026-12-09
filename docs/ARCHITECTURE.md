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