# Testing approach

## Approach

There are four kinds of checks. Each answers a different question.

| Kind | What it checks | How |
|---|---|---|
| Unit tests | Pure logic with no database: canonical JSON, the hashes, the API key rules, request validation, the check that a receiver makes on an export bundle | xUnit, no Docker needed in practice |
| Tests with a fake | A service with a fake repository (query rules, compliance rules) and a controller with a fake service (which outcome gives which status code) | xUnit, small hand-written fakes |
| Integration tests on a real PostgreSQL | The write flow, verification, retention, redaction, export and the compliance report, against a real database | xUnit and Testcontainers (a `postgres:16` container, migrations applied, tables emptied before every test) |
| Manual checks | Every endpoint and every status code, with the real running app | Postman, after each step |

### Why a real PostgreSQL

The chain lock, the unique constraints, the `jsonb` round trip and the precision of timestamps are behaviours of the database. A fake database would hide exactly the problems that this service exists to prevent. The tests for concurrency (many parallel writes, the same key sent in parallel) therefore run on a real database.

### How tampering is tested

The reviewer of this service will change a record directly in the database. The tests do the same: they run `UPDATE` and `DELETE` statements with SQL, and they also have helpers that change a record and recompute its hashes, with the secret key and without it. Each type of violation has a test that checks the `sequence` and the type that verification reports.

### Time

Retention and export depend on the time. A fixed clock (`TimeProvider`) makes records look old without touching their hashes, so the chain stays valid while the test runs.

## What is covered

| Area | Covered |
|---|---|
| Canonical JSON | Key order at every level, whitespace, arrays keep their order, numbers, null, and a fixed known output that guards the hash format |
| Hashes | Stable for the same input, changes with every input, 64 lowercase hex characters, time must be UTC, changes with the secret key, commitment of a sensitive value |
| API keys | 401 and 403 for every pair of role and endpoint, including that the regulator key works on the compliance endpoint only |
| Request validation | Required fields, payload must be an object, size limit, the rules for `sensitiveFields` |
| Idempotency | Missing header, same key with the same data (200), same key with other data (409), payload key order, a retry after archiving and after redaction |
| Write and chain | Sequence and genesis value, links between records, 50 parallel writes, the same key in parallel, the chain head follows every write |
| Verification | Every violation type, found in the first and in a later batch, a deleted record in the middle or at the start, a deleted last record, a record changed and rehashed without the key |
| Query | Every filter and their combinations, paging, order, `from` included and `to` excluded, the three kinds of time (UTC, local, no zone), the page size limit, archived records hidden |
| Retention | Old records archived and kept, a second run archives nothing new, no false alarm in verification, queries hide archived records |
| Redaction | The real value is removed, the record and its hashes do not change, verification stays intact, redacting twice, a retry does not bring the value back |
| Export | Scope by resource and by actor, archived records included, redaction does not change the bundle, size limit, a changed or removed record is found by the receiver's check |
| Compliance report | Only the events of that account, every event type, the period (inclusive and exclusive ends, the longest range), archived records, no payload, paging |

## Known limitations that the tests show

Some tests have `Known_limitation_` in their name. They assert a weakness on purpose, so that it is written down and proven and not only claimed.

| Test | What it shows |
|---|---|
| Someone who knows the secret key can rewrite the chain | The key is the protection. If it leaks, the chain can be rebuilt |
| An old chain head can be put back | A deleted last record can be hidden by restoring an older head, because the head is in the same database |
| The idempotency key is not part of the hash | A change to it is not detected |
| The archive flag is not part of the hash | A change to `archivedAt` is not detected |
| A commitment cannot be checked after redaction | The real value is gone, so nobody can compare |
| A bundle that is rebuilt completely looks valid | An export has no signature |
| The check cannot see a record that the server left out | The records of a scope are not numbered |

If one of these weaknesses is fixed later, its test will fail on purpose and must be changed to show the new behaviour.

## What is not covered, and why

| Not covered | Why |
|---|---|
| Load and speed tests | Not measured. Writes are serialized by design, and this is written down as a limitation |
| Very large tables | Tests use a handful of rows. The slow cases (high page numbers, no indexes, a long verification) are known and documented, not measured |
| The whole HTTP path in an automated test | The filters, controllers and services are tested one by one, and the whole path was checked by hand in Postman. A test through the web server (`WebApplicationFactory`) is the next step |
| The start of the application | That the service refuses to start without the secret key has no automated test |
| Several instances of the service | The lock is in the database, so it should hold, but it was not tested with more than one instance |
| Security testing | No penetration test, no scan of dependencies, no test of HTTPS |
| Static analysis and a linter | None was set up. The compiler and the tests are the only gates |
| Code coverage | Not measured |
| A build pipeline | None. The tests run on a developer machine |

## Trade-offs

- Real database tests are slower, because a container starts, but they test what matters. Fakes are used only where the question is a simple mapping, such as which outcome gives which status code.
- The fakes are written by hand and are small. They record what the service asked for, so a test can check the filter that reached the repository.
- Tests that assert a known limitation are uncommon, but they keep the documentation honest.

## How to run

```
dotnet test src/AuditLog.slnx
```

Docker must be running, because the integration tests start their own PostgreSQL container, separate from the development database.
