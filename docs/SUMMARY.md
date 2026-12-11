# Final engineering summary

## Plan and rationale

The task was a tamper-evident audit log: records can only be added, and a change or a deletion must be found. I worked in this order: requirements and assumptions, design, project setup, the core service with tests, then retention, redaction, export and the compliance report. The design came before the code, because the format of a hash cannot change once records exist. Docs were written while the code was written, in small commits.

## What was built

ASP.NET Core and PostgreSQL 16 in Docker Compose. Every record has a hash of its content and a keyed hash that links it to the previous record.

| Endpoint | Purpose |
|---|---|
| `POST /audit/events` | Add an event. The `Idempotency-Key` header is required |
| `GET /audit/events` | Query with filters and pages |
| `GET /audit/verify` | Walk the chain and report the first problem and its type |
| `POST /audit/retention/run` | Archive old records (soft delete) |
| `POST /audit/redact` | Remove the real value of a sensitive field |
| `GET /audit/export` | A bundle that a receiver can check without a secret |
| `GET /compliance/accounts/{id}/access` | Which events were recorded on one client account |

## Key decisions

- **Server time only.** One timestamp, set by the server, because a caller's clock cannot be trusted.
- **Idempotency key kept with the record.** No expiry and no cache, so a retry never creates a duplicate.
- **One lock for the chain.** A transaction lock in PostgreSQL, so two writes cannot split the chain. The price is that writes run one after another.
- **A secret key in the record hash, and a chain head.** The tests first showed that a deleted last record and a rebuilt chain were not found by hashes alone. A keyed hash and a one-row table that remembers the latest sequence close both gaps.
- **Redaction with a commitment.** The payload holds a commitment, the real value lives in another table, and removing it changes nothing that was hashed.
- **Export with its own plain chain.** The main chain uses a secret, so a receiver cannot check it. A bundle gets a second chain with plain SHA-256.
- **Compliance as a partial implementation.** The spec is under-specified on purpose, so one endpoint was built and the rest was written down with reasons.

## How it was validated

Unit tests, tests with fakes, and integration tests on a real PostgreSQL, including parallel writes and records changed directly in the database. Every endpoint and status code was also checked by hand in Postman. See `TESTING.md`.

## Risks and trade-offs

- Writes are serialized, which limits throughput.
- Pages are numbered, and there are no indexes on the filter columns, so queries on a very large table are slow.
- Verification reads the whole chain in one request.
- The secret key cannot be rotated, and the key in the repository is a public demo value.

## Assumptions

Callers send the events, and the service cannot see an access that no application recorded. The regulator, retention window and size limits are configuration values. Times without a zone are UTC.

## Limitations

- Someone who knows the secret key can rewrite the chain, and someone who saved an older chain head can delete the last record and put the old head back.
- An export has no signature, so a bundle that is rebuilt completely passes the receiver's check. Its hash should be sent through another channel.
- `actorId` is supplied by the caller and not verified, and the keys belong to roles, not to people.
- Redaction needs a field to be named when the event is written, and a real value is in plain text until it is redacted.
- The compliance report does not show the outcome of an access or the state of the chain, and it does not record who asked.
- No load test, no linter or static analysis, no signature on exports, and no pipeline.

Each limitation is also written in the architecture, and several have a test that proves it.

## How AI was used

AI helped with explanations, first drafts of code and documents, and reviews. I made the decisions and read the code: for example the permanent idempotency key, the secret key and one-row head, page numbers instead of a cursor, the simple export without a signature, and the size of the compliance part. AI was wrong in places, and a test or I found it. The log of what was asked, accepted, changed or refused is in `AI_LOG.md`.
