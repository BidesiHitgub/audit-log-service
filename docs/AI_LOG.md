# AI Usage Log

| Date | Prompt | AI output | Decision | Why |
|---|---|---|---|---|
| 2026-12-09 | Briefly explain the Scenario A requirement from the document | Short summary of Scenario A: write API, query API, hash chain and verify endpoint | Accepted | Needed to understand the core requirement before writing requirements |
| 2026-12-09 | How should authentication work? | Two API keys (writer, reader) in X-Api-Key header | Accepted | Simple, enough for a prototype, reusable for the regulator role in Scenario C |
| 2026-12-09 | How to handle duplicate writes? | Idempotency-Key header with expiry | Modified | Rejected expiry because it needs a cache and allows duplicates after expiry; key is stored permanently with the record as the event identifier |
| 2026-12-09 | Review my Payload entry | Found a contradiction (specific shape vs no validation) and a vague size | Modified | Fixed the contradiction and set a 64 KB limit |
| 2026-12-09 | Review my REQUIREMENTS.md | Fix heading spacing, add non-object payload check, add actorId limitation | Modified | Applied the fixes and kept the wording in my own style |
| 2026-12-09 | How should the sequence number be assigned? | First said database auto-number, then corrected: auto-number can skip values after a failed insert | Modified | Assign sequence in a locked transaction as last + 1, so skipped numbers do not look like tampering |
| 2026-12-09 | Draft the rest of the architecture doc | Sections on hash chain, canonical JSON, concurrency, redaction, API, verify | Modified | AI added extra items (hashVersion, duplicate-key rule, long redaction section). I removed them and kept only Scenario A items, to be added when needed |
| 2026-12-10 | Set up EF Core, DbContext and first migration | Entity class, DbContext with snake_case column names, unique index on idempotency key, sequence not auto-generated | Accepted | Matches the data model in the architecture doc; I read each line and checked the generated migration and the table in PostgreSQL |
| 2026-12-10 | Should models, services and tests be separate library projects? | Compared separate libraries with a single project and suggested a single API project plus a test project | Modified | I proposed separate libraries; after comparing setup cost and live-round navigation, I chose a single API project with folders and a separate test project |