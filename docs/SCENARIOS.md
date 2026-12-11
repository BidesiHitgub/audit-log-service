# The three scenarios: decomposition, execution and validation

Each table follows one scenario. "Decomposition" is how the work was split, "execution" is what was built, and "validation" is how it was checked. The decisions and their reasons are in `REQUIREMENTS.md`, and the design is in `ARCHITECTURE.md`.

## Scenario A: the core audit log

| Task | Execution | Validation |
|---|---|---|
| Requirements and assumptions | Entries on the payload, authentication and duplicate writes, then on timestamps, query and verification | Each entry has an ambiguity, an assumption, a reason, a risk and a mitigation |
| Design | Data model, hash formulas, canonical JSON, the chain lock, the verification algorithm | Reviewed before any code, and kept in step with the code afterwards |
| Project, database and migration | ASP.NET Core API, PostgreSQL in Docker Compose, EF Core migration applied at start | A fresh clone started from the README steps only |
| Hashing | `CanonicalJson` and `EventHasher` | Unit tests, including a fixed known output |
| Write API | API key and idempotency filters, request validation, a write service that takes the lock, finds duplicates, assigns the sequence and hashes | Tests on a real PostgreSQL with 50 parallel writes, and Postman for every status code |
| Query API | Filters, page numbers, order, UTC times | Tests of the rules with a fake, and of the filters on a real database, and Postman |
| Verification | A check of one record, a walk over the chain in batches, five violation types | Records changed and deleted directly in the database, in the first and in later batches |
| Two gaps found by the tamper tests | A deleted last record and a fully rebuilt chain were not detected. A secret key for the record hash and a one-row chain head close them | The tests that showed the gaps now show detection, and two tests remain as known limitations |

## Scenario B: retention, redaction and export

| Task | Execution | Validation |
|---|---|---|
| Retention | Soft delete with `archivedAt`, a run started with the admin key, archived records hidden unless asked for | Verification stays intact after archiving, written with a clock that makes records look old |
| Redaction | A caller lists sensitive fields, the payload keeps a commitment and the real value goes to its own table, an admin key removes it | The record and its hashes do not change after redaction, verification stays intact, and a retry does not bring the value back |
| Export | A bundle with a plain SHA-256 chain of its own, so that a receiver needs no database and no secret key, and a check for the receiver | Each change to a bundle is found by the check, and a bundle written to JSON and read back is still valid |
| Documentation | Requirements entries, design sections, README with the steps for a receiver | Compared with the code before committing |

## Scenario C: compliance reporting

| Task | Execution | Validation |
|---|---|---|
| Clarify the requirement | A clarified requirement and eight open questions, each with an assumption | The spec answers none of them on purpose, so each answer is written down as my own decision |
| Decide the boundary | A partial implementation: one report endpoint and a separate regulator key. The outcome of an access, the chain state in the report, a log of the regulator's own access and a PDF or dashboard are left out | Each item that was left out has a reason in the requirements |
| Build the part that was chosen | A regulator role that works on the compliance endpoint only, a service that checks the period, and a controller. It reuses the query code | Tests with fakes and on a real PostgreSQL, and Postman for every status code and every other key |
| Document the gap that matters most | An access that no application recorded is not in the report | Written in the requirements, the architecture and the README |
